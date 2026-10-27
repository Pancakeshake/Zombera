// UmaCivilianBaker.AtlasPolicy.cs
// The Unity-FREE decisions behind the crowd atlas pass: which importer size to use, which slots may
// join the shared atlas, the crowd height band, and the bookkeeping that makes every slot swap
// restorable.
//
// THIS FILE DELIBERATELY REFERS TO NOTHING IN UnityEngine, UMA OR UnityEditor. It is compiled into
// Zombera.Editor like any other partial, AND linked into tools/offline/tests/Zombera.OfflineTests.csproj,
// where none of those assemblies exist. That is the only way to test the swap/restore rule without a
// Unity bake, which the offline harness cannot do.

using System;
using System.Collections.Generic;

namespace Zombera.Editor
{
    /// <summary>
    ///     Pure rules for the crowd-only atlas. Every value here is a decision that a test can check
    ///     without an editor, so the risky part of a bake (which slots are touched) is provable offline;
    ///     only UMA actually packing the atlas needs Unity.
    /// </summary>
    internal static class UmaCivilianAtlasPolicy
    {
        /// <summary>Smallest atlas/importer size the policy will hand back for a crowd bake.</summary>
        public const int MinAtlasSize = 32;

        /// <summary>Largest atlas/importer size the policy will hand back (Unity's importer ceiling).</summary>
        public const int MaxAtlasSize = 8192;

        /// <summary>
        ///     The legacy importer floor. The old expression was
        ///     <c>Clamp(Max(2048, atlasSize), 2048, 8192)</c>, which for the legacy request
        ///     (<c>atlasSize == 0</c>) is exactly 2048 - kept so legacy bakes import byte-identically.
        /// </summary>
        public const int LegacyTextureFloor = 2048;

        /// <summary>Lower end of the DNA band the garment assets were fitted against.</summary>
        public const float CrowdHeightMin = 0.48f;

        /// <summary>Upper end of the DNA band the garment assets were fitted against.</summary>
        public const float CrowdHeightMax = 0.52f;

        // Hair cards and eyelashes keep their own UMA hair materials (UMA_Hair_Std / UMA_Hair_Aniso):
        // they use anisotropic hair shading the shared crowd material does not reproduce, and they are a
        // small share of the texture budget. Everything else (body skin, eyes, inner mouth, brows, beard,
        // every garment) joins the atlas.
        private static readonly string[] SeparateSlotTokens = { "hair", "lash" };

        /// <summary>
        ///     Importer <c>maxTextureSize</c> for a bake. A crowd bake is capped AT its atlas size - the
        ///     report measured a 1024 request still importing at 2048 because the old expression floored
        ///     it at 2048. A legacy bake (<paramref name="atlasSize" /> &lt;= 0) keeps 2048.
        /// </summary>
        public static int MaxTextureSize(int atlasSize)
        {
            if (atlasSize <= 0) return LegacyTextureFloor;

            if (atlasSize < MinAtlasSize) return MinAtlasSize;
            return atlasSize > MaxAtlasSize ? MaxAtlasSize : atlasSize;
        }

        /// <summary>
        ///     True when a slot should join the shared crowd atlas. Unnamed slots are left alone: a slot
        ///     whose identity cannot be read is not one to rewrite.
        /// </summary>
        public static bool ShouldAtlasSlot(string slotId)
        {
            if (string.IsNullOrEmpty(slotId)) return false;

            for (var i = 0; i < SeparateSlotTokens.Length; i++)
            {
                if (slotId.IndexOf(SeparateSlotTokens[i], StringComparison.OrdinalIgnoreCase) >= 0)
                    return false;
            }

            return true;
        }

        /// <summary>
        ///     A slot may only wear the shared atlas if its current material has the same channel shape as
        ///     the atlas material. Moving a slot with a different channel count across would leave the
        ///     extra textures unprocessed, so it is refused rather than guessed at.
        /// </summary>
        public static bool SameChannelShape(IReadOnlyList<string> expected, IReadOnlyList<string> actual)
        {
            if (expected == null || actual == null) return false;
            if (expected.Count != actual.Count || expected.Count == 0) return false;

            for (var i = 0; i < expected.Count; i++)
            {
                if (!string.Equals(expected[i], actual[i], StringComparison.Ordinal)) return false;
            }

            return true;
        }

        /// <summary>Clamps a crowd height into the fit-proven band; NaN falls back to the band's middle.</summary>
        public static float ClampCrowdHeight(float height)
        {
            if (float.IsNaN(height)) return (CrowdHeightMin + CrowdHeightMax) * 0.5f;

            if (height < CrowdHeightMin) return CrowdHeightMin;
            return height > CrowdHeightMax ? CrowdHeightMax : height;
        }

        /// <summary>True when a texture would be written larger than <paramref name="cap" />.</summary>
        public static bool NeedsDownscale(int width, int height, int cap)
        {
            if (cap <= 0) return false;
            return width > cap || height > cap;
        }

        /// <summary>
        ///     Fits a texture inside a square cap, preserving aspect ratio and never scaling up.
        /// </summary>
        public static void FitWithin(int width, int height, int cap, out int fitWidth, out int fitHeight)
        {
            fitWidth = width < 1 ? 1 : width;
            fitHeight = height < 1 ? 1 : height;

            if (!NeedsDownscale(fitWidth, fitHeight, cap)) return;

            var longest = fitWidth > fitHeight ? fitWidth : fitHeight;
            var scale = cap / (double)longest;

            fitWidth = RoundAtLeastOne(fitWidth * scale);
            fitHeight = RoundAtLeastOne(fitHeight * scale);
        }

        private static int RoundAtLeastOne(double value)
        {
            var rounded = (int)Math.Round(value, MidpointRounding.AwayFromZero);
            return rounded < 1 ? 1 : rounded;
        }
    }

    /// <summary>
    ///     Records each slot's <c>altMaterial</c> BEFORE it is replaced, so the swap can be undone in a
    ///     <c>finally</c> even when UMA throws halfway through a generate.
    ///     <para>
    ///         Recording is first-wins: a slot recorded twice keeps the FIRST previous value, because the
    ///         second value is already the crowd atlas - restoring it would leave the atlas on the slot.
    ///     </para>
    /// </summary>
    internal sealed class SlotMaterialSwapPlan<TMaterial> where TMaterial : class
    {
        private readonly List<int> _indices = new List<int>();
        private readonly List<TMaterial> _previous = new List<TMaterial>();
        private readonly Dictionary<int, int> _recorded = new Dictionary<int, int>();

        public int Count => _indices.Count;

        public int IndexAt(int position) => _indices[position];

        public TMaterial PreviousAt(int position) => _previous[position];

        /// <summary>Records a slot's previous material. False when that slot was already recorded.</summary>
        public bool Record(int slotIndex, TMaterial previous)
        {
            if (_recorded.ContainsKey(slotIndex)) return false;

            _recorded.Add(slotIndex, _indices.Count);
            _indices.Add(slotIndex);
            _previous.Add(previous);
            return true;
        }

        /// <summary>
        ///     Applies every recorded previous value, newest first, then clears the plan. Applying in
        ///     reverse order means a nested swap (should one ever exist) unwinds the way it was applied.
        /// </summary>
        public void Restore(Action<int, TMaterial> apply)
        {
            if (apply == null) return;

            for (var i = _indices.Count - 1; i >= 0; i--)
                apply(_indices[i], _previous[i]);

            Clear();
        }

        public void Clear()
        {
            _indices.Clear();
            _previous.Clear();
            _recorded.Clear();
        }
    }

    /// <summary>
    ///     How a crowd atlas channel's pixels must be stored and imported.
    ///     <para>
    ///         DIFFUSE is the only COLOUR channel: linear values are gamma-encoded to sRGB on write and
    ///         imported sRGB. Everything else (normal, metallic/smoothness, masks) is DATA: linear bytes
    ///         imported linear. <see cref="UmaCivilianTextureChannel.Other" /> is deliberately data too -
    ///         an unrecognised channel is never guessed to be colour.
    ///     </para>
    /// </summary>
    internal enum UmaCivilianTextureChannel
    {
        Diffuse,
        Normal,
        MetallicSmoothness,
        Mask,
        Other
    }

    /// <summary>
    ///     Pure rules for the PIXELS a crowd atlas becomes. Two measured defects live here, both invisible
    ///     to the swap/restore logic and both provable without Unity:
    ///     <para>
    ///         1. COLOUR SPACE. UMA creates every generated channel RenderTexture with
    ///         <c>RenderTextureReadWrite.Linear</c> (TextureProcessPro.cs), so <c>ReadPixels</c> hands back
    ///         LINEAR bytes. The diffuse channel is a COLOUR: writing its linear 8-bit values and then
    ///         declaring the PNG sRGB makes the shader decode them a second time (8-bit linear bands are
    ///         also badly spaced in the darks). It is therefore gamma-encoded to sRGB on write and imported
    ///         sRGB, so the shader's one decode returns the value UMA rendered. Measured on the round-2
    ///         bake: the male body albedo mean (226,168,132) times the profile skin colour (0.93,0.78,0.64)
    ///         should be (210,131,84); the atlas skin region is (166,57,22), which is that value decoded a
    ///         second time. Data channels (normal, metallic/smoothness, masks) are not colour and stay
    ///         linear bytes imported linear. The legacy (non-crowd) path keeps the old verbatim write and
    ///         sRGB declaration, so its output is unchanged.
    ///     </para>
    ///     <para>
    ///         2. TRANSPARENT-BLACK BLEED. UMA fills every unused atlas texel with transparent black. The
    ///         imported atlas then gets mipmaps, and at any mip level the averaging pulls that black into
    ///         each island's colour. It is worst for the 4x4 <c>&lt;Item&gt;_Albedo_Mask</c> textures the
    ///         clothing pipeline generates - a 4-pixel island in a 1024 atlas is effectively black at mip 4,
    ///         which is why the same white shirt that measured (255,255,255) renders flat black after
    ///         atlasing. Filling the transparent texels with the nearest opaque colour before writing
    ///         stops the bleed; the idle background is never sampled for colour, only through mips. The
    ///         fill runs BEFORE any colour conversion, i.e. on the linear bytes.
    ///     </para>
    /// </summary>
    internal static class UmaCivilianTexturePolicy
    {
        private static readonly string[] DiffuseTokens =
            { "maintex", "basemap", "diffuse", "albedo", "basecolor", "base_color" };

        private static readonly string[] NormalTokens = { "bump", "normal" };
        private static readonly string[] MetallicTokens = { "metallic", "gloss", "smooth", "specular" };
        private static readonly string[] MaskTokens = { "mask", "occlusion" };

        /// <summary>
        ///     The sRGB transfer curve (IEC 61966-2-1), tabulated for every linear byte. Built once and
        ///     pure: no Unity state is read.
        /// </summary>
        private static readonly byte[] LinearToSrgbTable = BuildLinearToSrgbTable();

        /// <summary>
        ///     The channel a shader texture property carries. The NAME decides: the crowd material's
        ///     diffuse slot is <c>_BaseMap</c> (or <c>_MainTex</c> on the legacy shaders), and a data map
        ///     names itself by what it stores.
        /// </summary>
        public static UmaCivilianTextureChannel ClassifyChannel(string propertyName)
        {
            if (string.IsNullOrEmpty(propertyName)) return UmaCivilianTextureChannel.Other;

            var name = propertyName.ToLowerInvariant();
            // DATA names are checked first: a mask whose name also mentions albedo (an "albedo mask"
            // source map) is data, and only a plain diffuse/albedo slot is COLOUR.
            if (ContainsToken(name, NormalTokens)) return UmaCivilianTextureChannel.Normal;
            if (ContainsToken(name, MetallicTokens)) return UmaCivilianTextureChannel.MetallicSmoothness;
            if (ContainsToken(name, MaskTokens)) return UmaCivilianTextureChannel.Mask;
            if (ContainsToken(name, DiffuseTokens)) return UmaCivilianTextureChannel.Diffuse;
            return UmaCivilianTextureChannel.Other;
        }

        /// <summary>
        ///     True when the crowd bake must gamma-encode this channel's linear read-back to sRGB before
        ///     <c>EncodeToPNG</c>. Only DIFFUSE is colour; the legacy path never converts.
        /// </summary>
        public static bool EncodeSrgbOnWrite(bool isCrowd, string propertyName)
        {
            return isCrowd && ClassifyChannel(propertyName) == UmaCivilianTextureChannel.Diffuse;
        }

        /// <summary>
        ///     True when the bytes written for this bake are linear DATA and must be imported as linear.
        ///     Crowd DIFFUSE is the exception: its bytes were gamma-encoded to sRGB, so it imports as
        ///     colour. The legacy path is left on the old sRGB declaration and is byte-identical.
        /// </summary>
        public static bool WrittenBytesAreLinear(bool isCrowd, string propertyName)
        {
            if (!isCrowd) return false;
            return ClassifyChannel(propertyName) != UmaCivilianTextureChannel.Diffuse;
        }

        /// <summary>The linear-to-sRGB transfer for one byte. Alpha-free: callers only pass colour.</summary>
        public static byte LinearToSrgbByte(byte linear) => LinearToSrgbTable[linear];

        /// <summary>
        ///     Gamma-encodes the RGB of an RGBA32 buffer in place, linear -> sRGB, and leaves alpha
        ///     untouched (alpha is coverage, not colour). Returns the texel count converted, 0 when the
        ///     buffer is unusable.
        /// </summary>
        public static int EncodeLinearToSrgb(byte[] rgba, int width, int height)
        {
            if (rgba == null || width <= 0 || height <= 0) return 0;

            var texels = (long)width * height;
            if (rgba.LongLength < texels * 4) return 0;

            for (long i = 0; i < texels; i++)
            {
                var offset = (int)(i * 4);
                rgba[offset] = LinearToSrgbTable[rgba[offset]];
                rgba[offset + 1] = LinearToSrgbTable[rgba[offset + 1]];
                rgba[offset + 2] = LinearToSrgbTable[rgba[offset + 2]];
            }

            return (int)texels;
        }

        private static bool ContainsToken(string name, string[] tokens)
        {
            for (var i = 0; i < tokens.Length; i++)
            {
                if (name.IndexOf(tokens[i], StringComparison.Ordinal) >= 0) return true;
            }

            return false;
        }

        private static byte[] BuildLinearToSrgbTable()
        {
            var table = new byte[256];
            for (var i = 0; i < table.Length; i++)
            {
                var linear = i / 255.0;
                var srgb = linear <= 0.0031308
                    ? linear * 12.92
                    : 1.055 * Math.Pow(linear, 1.0 / 2.4) - 0.055;
                var rounded = (int)Math.Round(srgb * 255.0, MidpointRounding.AwayFromZero);
                table[i] = (byte)(rounded < 0 ? 0 : rounded > 255 ? 255 : rounded);
            }

            return table;
        }

        /// <summary>
        ///     Replaces every fully transparent texel with the RGB of the nearest opaque texel and makes it
        ///     opaque. A breadth-first fill seeded from the opaque texels, so each transparent run gets the
        ///     colour of its closest island and mip levels average island colour instead of black.
        ///     Returns the number of texels filled (0 when the image is already fully opaque or empty).
        ///     <paramref name="rgba" /> is four bytes per texel, row 0 first, exactly what
        ///     <c>Texture2D.GetRawTextureData&lt;byte&gt;()</c> returns for RGBA32.
        /// </summary>
        public static int PadTransparentPixels(byte[] rgba, int width, int height)
        {
            if (rgba == null || width <= 0 || height <= 0) return 0;

            var texels = (long)width * height;
            if (rgba.LongLength < texels * 4) return 0;

            var filled = 0;
            var queue = new Queue<int>((int)Math.Min(texels, 1 << 20));

            for (var i = 0; i < texels; i++)
            {
                if (rgba[i * 4 + 3] != 0) queue.Enqueue((int)i);
            }

            while (queue.Count > 0)
            {
                var index = queue.Dequeue();
                var source = index * 4;
                var x = index % width;

                Spread(rgba, width, height, source, index - 1, x > 0, queue, ref filled);
                Spread(rgba, width, height, source, index + 1, x < width - 1, queue, ref filled);
                Spread(rgba, width, height, source, index - width, index >= width, queue, ref filled);
                Spread(rgba, width, height, source, index + width, index + width < texels, queue, ref filled);
            }

            return filled;
        }

        private static void Spread(
            byte[] rgba, int width, int height, int source, int target, bool inBounds,
            Queue<int> queue, ref int filled)
        {
            if (!inBounds || target < 0 || target >= width * height) return;

            var destination = target * 4;
            if (rgba[destination + 3] != 0) return;

            rgba[destination] = rgba[source];
            rgba[destination + 1] = rgba[source + 1];
            rgba[destination + 2] = rgba[source + 2];
            rgba[destination + 3] = 255;
            filled++;
            queue.Enqueue(target);
        }
    }

    /// <summary>
    ///     Totals the PNG bytes a bake actually writes, plus the largest written dimension. The
    ///     per-prefab <c>atlasMB</c> estimate counts every referenced texture, including the shared
    ///     project assets that are REUSED rather than written, so it cannot answer "how much did this
    ///     bake add"; this can.
    /// </summary>
    internal sealed class TextureWriteBudget
    {
        private long _bytes;

        public int Count { get; private set; }

        public int MaxDimension { get; private set; }

        public long Bytes => _bytes;

        public float Megabytes => (float)(_bytes / 1048576d);

        public void Add(long bytes, int width, int height)
        {
            Count++;
            if (bytes > 0) _bytes += bytes;

            var dimension = width > height ? width : height;
            if (dimension > MaxDimension) MaxDimension = dimension;
        }
    }
}
