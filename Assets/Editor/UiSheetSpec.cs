using System.Collections.Generic;
using UnityEditor;
using UnityEngine;

namespace Zombera.Editor
{
    /// <summary>
    ///     Everything that differs from one sliced UI sheet to the next: where it is, what its tiles are called, how
    ///     its edges are keyed, and the space the art has to fit.
    /// </summary>
    /// <remarks>
    ///     THE SLICER IS OTHERWISE SHEET-AGNOSTIC, and this exists to keep it that way. The second sheet made the
    ///     distinction unavoidable - the tab buttons and the pause/speed buttons are cut by exactly the same
    ///     measurement, and differ only in their names, their paths and their ceiling. Duplicating the slicer to
    ///     change six values would have made a second home for everything its remarks record the hard way: that a
    ///     cutoff below the halo bridges neighbours into one tile, that a split may only happen on a line clear
    ///     ACROSS THE WHOLE BLOCK or a glyph's waist cuts an icon in half, and that tile rects are in Unity
    ///     coordinates or the whole sheet comes back mirrored while every sprite still looks plausible.
    ///     <para>
    ///         FIELDS RATHER THAN A CONSTRUCTOR, because every one of these is a fact about a piece of art and the
    ///         initialiser is the most readable place to state it.
    ///     </para>
    /// </remarks>
    public sealed class UiSheetSpec
    {
        // ── Where it is ───────────────────────────────────────────────────────

        /// <summary>The sheet, as an <c>Assets/</c> path.</summary>
        public string SheetPath;

        /// <summary>Where the measured rects and the verification report are written.</summary>
        public string RectsPath;

        /// <summary>Name the queued slice job runs under, so the status file names the sheet it cut.</summary>
        public string JobName;

        /// <summary>One PNG per tile plus a contact sheet, written for INSPECTION only - never under Assets/.</summary>
        public string CropFolder;

        // ── What its tiles are called ─────────────────────────────────────────

        /// <summary>Columns of the sheet, left to right. Row 0 becomes <c>Name(c)</c>, row 1 <c>SelectedName(c)</c>.</summary>
        public string[] Columns;

        /// <summary>Prefix every tile name carries, e.g. <c>"Tab_"</c>.</summary>
        public string NamePrefix = string.Empty;

        /// <summary>Suffix for the lit state, so an unqualified name is the resting one.</summary>
        public string SelectedSuffix = "_Selected";

        /// <summary>Name of the child on each button that carries the lit art.</summary>
        /// <remarks>
        ///     A CHILD NODE RATHER THAN A SPRITE SWAP, so the pair lives in the prefab and both states are visible
        ///     there rather than inferred. The runtime toggles it by this name, and states the name itself because a
        ///     runtime assembly cannot reference this editor one - the prefab is what ties the two together, and the
        ///     binder's verification reads it back by name, so a rename that missed a side fails there.
        /// </remarks>
        public string SelectedOverlayName = "Selected";

        /// <summary>Which row of the sheet carries the lit state: 0 for the top row, 1 for the bottom.</summary>
        /// <remarks>
        ///     DECLARED RATHER THAN INFERRED, AND THAT IS A RETREAT FROM A HEURISTIC THAT DID NOT GENERALISE. The
        ///     slicer used to work it out by measuring mean (red - blue) per row, which is fine while the lit art is
        ///     gold and wrong the moment it is green. Measured on both sheets, over each row's opaque pixels:
        ///     <code>
        ///       JobButtons     dark   luminance  52.1   saturation  41.6
        ///                      gold   luminance 132.8   saturation 178.5
        ///       PauseButtons   dark   luminance  46.6   saturation  42.0
        ///                      green  luminance  55.5   saturation  57.0
        ///     </code>
        ///     The tab art separates on brightness by 2.5x and on saturation by 4x. The pause art separates on
        ///     NEITHER - 1.2x and 1.4x - because it distinguishes the lit state by HUE, a green frame where the
        ///     resting art has an equally bright gold one. No single statistic covers both, so the sheet states the
        ///     answer and the report prints both rows' measurements beside it, which is what lets a person see at a
        ///     glance whether the declaration still matches the art.
        /// </remarks>
        public int LitRowIndex = 1;

        // ── How its edges are keyed ───────────────────────────────────────────

        /// <summary>Alpha at or below which a pixel is empty on this sheet. Measured, never guessed.</summary>
        public int AlphaCutoff = 200;

        /// <summary>Ceiling the importer may not go below, or the sheet is silently crushed.</summary>
        /// <remarks>
        ///     PER SHEET, because it is really "how big is this art" rather than a setting. The tab sheet is 1983
        ///     wide and 2048 holds it; the pause sheet is 2172 and does not, so its spec asks for 4096. A shared
        ///     constant would either crush one sheet or over-allocate for the other, and the crushing is silent -
        ///     the inspector preview still draws the source.
        /// </remarks>
        public int MaxTextureSize = 2048;

        // ── The space the art has to fit ──────────────────────────────────────

        /// <summary>Height the row gives a tile, in canvas units at the 1920x1080 reference.</summary>
        public float SlotHeight = 100f;

        /// <summary>Width of the region the row lives in, in canvas units.</summary>
        public float RegionWidth = 1920f;

        /// <summary>Spacing and padding the row spends before any tile is placed.</summary>
        public float Chrome;

        // ── Derived ───────────────────────────────────────────────────────────

        /// <summary>One resting tile and one lit tile per column.</summary>
        public int TileCount => Columns.Length * 2;

        /// <summary>The aspect at which this row's tiles would exactly fill their region.</summary>
        /// <remarks>
        ///     A CEILING, NOT A REQUIREMENT - art drawn narrower than this still fits, it simply leaves the rest of
        ///     the region empty. Only art drawn WIDER overflows, because the tile's height is fixed and its width
        ///     follows its aspect.
        /// </remarks>
        public float TargetAspect => (RegionWidth - Chrome) / Columns.Length / SlotHeight;

        /// <summary>Sprite name for a column in the resting state.</summary>
        public string Name(int column)
        {
            return NamePrefix + Columns[column];
        }

        /// <summary>Sprite name for a column in the lit state.</summary>
        public string SelectedName(int column)
        {
            return Name(column) + SelectedSuffix;
        }

        private readonly Dictionary<string, Sprite> _cache = new();

        /// <summary>Loads a published tile by name, or null if the sheet does not carry that name.</summary>
        /// <remarks>
        ///     <c>LoadAllAssetsAtPath</c>, NOT <c>LoadAssetAtPath</c>. A tile cut through the <c>TextureImporter</c>
        ///     is a SUB-asset of the sheet, and the single-asset call returns only the first sprite on the texture -
        ///     which reads as "the sheet was never sliced" rather than as the wrong call being used.
        /// </remarks>
        public Sprite Sprite(string name)
        {
            if (string.IsNullOrEmpty(name)) return null;
            if (_cache.TryGetValue(name, out var cached) && cached != null) return cached;

            foreach (var asset in AssetDatabase.LoadAllAssetsAtPath(SheetPath))
            {
                if (asset is not Sprite sprite || sprite.name != name) continue;

                _cache[name] = sprite;
                return sprite;
            }

            return null;
        }

        /// <summary>The mean aspect of the resting tiles, or 0 if they are not published yet.</summary>
        public float MeanRestingAspect()
        {
            var sum = 0f;
            var found = 0;

            for (var column = 0; column < Columns.Length; column++)
            {
                var sprite = Sprite(Name(column));
                if (sprite == null || sprite.rect.height <= 0f) continue;

                sum += sprite.rect.width / sprite.rect.height;
                found++;
            }

            return found == 0 ? 0f : sum / found;
        }

        /// <summary>Drops the cache, so a re-slice is picked up without restarting the editor.</summary>
        public void Invalidate()
        {
            _cache.Clear();
        }
    }
}
