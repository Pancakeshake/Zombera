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
