#region

using System;
using System.Collections.Generic;
using TMPro;
using UnityEngine;
using UnityEngine.UI;
using Zombera.Characters;

#endregion

namespace Zombera.UI.SquadManagement
{
    /// <summary>
    ///     One squad member's stat levels, flattened for the overview matrix.
    /// </summary>
    /// <remarks>
    ///     Levels are held in a flat array indexed by <c>(int)UnitStatKey</c> rather than a dictionary
    ///     or a field per stat, so the matrix can add a column without changing this type, and so the
    ///     per-cell read on refresh is an array index instead of a lookup.
    /// </remarks>
    public readonly struct SquadOverviewMemberData
    {
        private readonly int[] _levelsByStatKey;

        public SquadOverviewMemberData(string id, string displayName, int[] levelsByStatKey)
        {
            Id = id;
            DisplayName = displayName;
            _levelsByStatKey = levelsByStatKey;
        }

        public string Id { get; }

        public string DisplayName { get; }

        public int GetLevel(UnitStatKey key)
        {
            if (_levelsByStatKey == null) return 0;

            var index = (int)key;
            return index >= 0 && index < _levelsByStatKey.Length ? _levelsByStatKey[index] : 0;
        }

        /// <summary>
        ///     Samples every trainable stat from a live <see cref="UnitStats" />.
        /// </summary>
        public static SquadOverviewMemberData FromStats(string id, string displayName, UnitStats stats)
        {
            var levels = new int[UnitStatKeyCount];
            if (stats != null)
                for (var i = 0; i < UnitStatCatalog.TrainableStatKeys.Length; i++)
                {
                    var key = UnitStatCatalog.TrainableStatKeys[i];
                    levels[(int)key] = stats.GetStatLevel(key);
                }

            return new SquadOverviewMemberData(id, displayName, levels);
        }

        /// <summary>
        ///     Highest <see cref="UnitStatKey" /> value plus one — the array size that can hold any key.
        /// </summary>
        private static readonly int UnitStatKeyCount = ComputeStatKeyCount();

        private static int ComputeStatKeyCount()
        {
            var values = (UnitStatKey[])Enum.GetValues(typeof(UnitStatKey));
            var max = 0;
            for (var i = 0; i < values.Length; i++)
                if ((int)values[i] > max) max = (int)values[i];

            return max + 1;
        }
    }

    /// <summary>
    ///     The squad overview: every member's attributes and skills as a single matrix, so the two tiers
    ///     can be compared across the whole squad at once.
    /// </summary>
    /// <remarks>
    ///     WHY A MATRIX AND NOT ANOTHER PER-MEMBER CARD. The per-member skills surfaces answer "how good
    ///     is this pawn". Splitting the flat stat list into attributes and skills was done so the player
    ///     could answer a different question — "who should I assign where" — and that question is
    ///     comparative. It needs every member side by side, which is a matrix, not a detail view.
    ///     <para>
    ///         The two tiers are columns groups separated by a gap and tinted differently (attributes
    ///         warm, skills cool) rather than being two separate panels, so the tiers stay visually
    ///         distinct while a row still reads as one member.
    ///     </para>
    ///     <para>
    ///         Rows are rebuilt ONLY when the roster changes; a value refresh rewrites cell text in
    ///         place. The roster panel next to this one destroys and recreates every row on each 1 s
    ///         tick, which for a 18-column matrix would be ~380 GameObjects per second. Column
    ///         definitions come from <see cref="UnitStatCatalog" />, so a new stat appears here with no
    ///         change to this file.
    ///     </para>
    /// </remarks>
    public sealed class SquadOverviewTabController : MonoBehaviour
    {
        private const float NameColumnWidth = 120f;
        private const float CellWidth = 42f;
        private const float CellHeight = 24f;
        private const float RowSpacing = 2f;
        private const float TierGap = 16f;
        private const float ColumnGutter = 8f;

        private static readonly Color AttributeTint = new(0.96f, 0.84f, 0.55f, 1f);
        private static readonly Color SkillTint = new(0.68f, 0.84f, 0.96f, 1f);
        private static readonly Color MutedTint = new(0.62f, 0.60f, 0.54f, 1f);
        private static readonly Color BandColor = new(0.22f, 0.22f, 0.20f, 1f);
        private static readonly Color RowColor = new(0.17f, 0.17f, 0.16f, 0.85f);
        private static readonly Color RowAlternateColor = new(0.195f, 0.195f, 0.18f, 0.85f);

        private readonly List<SquadOverviewMemberData> _members = new();
        private readonly List<OverviewRowView> _rows = new();

        private static readonly UnitStatKey[] AttributeColumns = BuildAttributeColumns();
        private static readonly UnitStatKey[] SkillColumns = BuildSkillColumns();

        private TMP_Text _contextText;
        private TMP_FontAsset _fontAsset;
        private RectTransform _hostRoot;
        private RectTransform _listContent;
        private TMP_Text _emptyText;
        private Sprite _panelSprite;
        private Sprite _slotSprite;

        private sealed class OverviewRowView
        {
            public TMP_Text[] AttributeCells;
            public Image Background;
            public TMP_Text Name;
            public RectTransform Root;
            public TMP_Text[] SkillCells;
        }

        private static UnitStatKey[] BuildAttributeColumns()
        {
            var attributes = UnitStatCatalog.AllAttributeTypes;
            var keys = new UnitStatKey[attributes.Length];
            for (var i = 0; i < attributes.Length; i++) keys[i] = attributes[i].ToStatKey();
            return keys;
        }

        private static UnitStatKey[] BuildSkillColumns()
        {
            var skills = UnitStatCatalog.AllSkillTypes;
            var keys = new List<UnitStatKey>(skills.Length);
            for (var i = 0; i < skills.Length; i++)
            {
                var key = skills[i].ToStatKey();

                // A speciality has no column of its own; its base level is the column.
                if (UnitStatCatalog.HasBase(key)) continue;

                keys.Add(key);
            }

            return keys.ToArray();
        }

        /// <summary>First three letters, upper-cased. Derives from the key so a new stat gets one free.</summary>
        private static string Abbreviate(UnitStatKey key)
        {
            var name = UnitStatCatalog.GetDisplayName(key);
            return name.Length <= 3 ? name.ToUpperInvariant() : name.Substring(0, 3).ToUpperInvariant();
        }

        public void Build(RectTransform host, TMP_FontAsset font, Sprite panelBackground, Sprite slotBackground)
        {
            _hostRoot = host;
            _fontAsset = font;
            _panelSprite = panelBackground;
            _slotSprite = slotBackground;

            JobsTabUIPrimitives.ClearChildren(_hostRoot);

            var header = JobsTabUIPrimitives.CreateRect("Header", _hostRoot);
            JobsTabUIPrimitives.Stretch(header, new Vector2(0f, 1f), new Vector2(1f, 1f),
                new Vector2(6f, -6f), new Vector2(-6f, -66f));
            JobsTabUIPrimitives.AddImage(header, new Color(0.20f, 0.20f, 0.18f, 0.98f), _panelSprite)
                .type = Image.Type.Sliced;

            var title = JobsTabUIPrimitives.CreateText(header, "SQUAD OVERVIEW", 22f,
                new Color(0.95f, 0.91f, 0.78f, 1f), FontStyles.Bold, TextAlignmentOptions.MidlineLeft, _fontAsset);
            JobsTabUIPrimitives.Stretch(title.rectTransform, new Vector2(0f, 0f), new Vector2(0.34f, 1f),
                new Vector2(10f, 0f), Vector2.zero);

            _contextText = JobsTabUIPrimitives.CreateText(header, "No squad members.", 13f, MutedTint,
                FontStyles.Bold, TextAlignmentOptions.MidlineLeft, _fontAsset);
            JobsTabUIPrimitives.Stretch(_contextText.rectTransform, new Vector2(0.34f, 0f), new Vector2(1f, 1f),
                Vector2.zero, new Vector2(-10f, 0f));

            var frame = JobsTabUIPrimitives.CreateRect("OverviewFrame", _hostRoot);
            JobsTabUIPrimitives.Stretch(frame, Vector2.zero, Vector2.one, new Vector2(6f, 6f), new Vector2(-6f, -72f));
            JobsTabUIPrimitives.AddImage(frame, new Color(0.14f, 0.14f, 0.13f, 0.98f), _panelSprite)
                .type = Image.Type.Sliced;

            JobsTabUIPrimitives.BuildVerticalScroll(frame, new Vector2(6f, 6f), new Vector2(-6f, -6f),
                out _listContent);

            BuildColumnHeaders(_listContent);

            _emptyText = JobsTabUIPrimitives.CreateText(_listContent, "No squad members to compare yet.", 14f,
                MutedTint, FontStyles.Bold, TextAlignmentOptions.Center, _fontAsset);
            var emptyLayout = _emptyText.gameObject.AddComponent<LayoutElement>();
            emptyLayout.preferredHeight = 40f;
            emptyLayout.minHeight = 40f;
            _emptyText.gameObject.SetActive(false);
        }

        private void BuildColumnHeaders(RectTransform parent)
        {
            // Band row: one label spanning each tier's columns.
            var bandRow = CreateRowContainer(parent, "TierBands", CellHeight);
            CreateSpacer(bandRow, NameColumnWidth);
            CreateSpacer(bandRow, ColumnGutter);

            CreateBand(bandRow, "ATTRIBUTES", AttributeColumns.Length, AttributeTint);
            CreateSpacer(bandRow, TierGap);
            CreateBand(bandRow, "SKILLS", SkillColumns.Length, SkillTint);

            // Abbreviation row: one cell per column, in tier order.
            var abbreviationRow = CreateRowContainer(parent, "ColumnLabels", CellHeight);
            CreateSpacer(abbreviationRow, NameColumnWidth);
            CreateSpacer(abbreviationRow, ColumnGutter);

            for (var i = 0; i < AttributeColumns.Length; i++)
                CreateCell(abbreviationRow, Abbreviate(AttributeColumns[i]), MutedTint, FontStyles.Bold, CellHeight);

            CreateSpacer(abbreviationRow, TierGap);

            for (var i = 0; i < SkillColumns.Length; i++)
                CreateCell(abbreviationRow, Abbreviate(SkillColumns[i]), MutedTint, FontStyles.Bold, CellHeight);
        }

        private void CreateBand(RectTransform parent, string label, int columnCount, Color tint)
        {
            var width = CellWidth * columnCount;
            var band = JobsTabUIPrimitives.CreateRect("Band_" + label, parent);
            var layout = band.gameObject.AddComponent<LayoutElement>();
            layout.minWidth = width;
            layout.preferredWidth = width;
            layout.flexibleWidth = 0f;
            layout.preferredHeight = CellHeight;
            JobsTabUIPrimitives.AddImage(band, BandColor, _slotSprite).type = Image.Type.Sliced;

            var text = JobsTabUIPrimitives.CreateText(band, label, 12f, tint, FontStyles.Bold,
                TextAlignmentOptions.Center, _fontAsset);
            JobsTabUIPrimitives.Stretch(text.rectTransform, Vector2.zero, Vector2.one, Vector2.zero, Vector2.zero);
        }

        public void SetMembers(IReadOnlyList<SquadOverviewMemberData> source)
        {
            var needsRebuild = source == null || source.Count != _members.Count;

            if (!needsRebuild)
                for (var i = 0; i < source.Count; i++)
                    if (!string.Equals(source[i].Id, _members[i].Id, StringComparison.Ordinal))
                    {
                        needsRebuild = true;
                        break;
                    }

            _members.Clear();
            if (source != null)
                for (var i = 0; i < source.Count; i++)
                    _members.Add(source[i]);

            if (needsRebuild) RebuildRows();

            RefreshValues();
        }

        public void SetSquadName(string squadName)
        {
            if (_contextText == null) return;

            _contextText.text = _members.Count == 0
                ? "No squad members."
                : $"{squadName} — {_members.Count} member{(_members.Count == 1 ? string.Empty : "s")}, attributes and skills by stat";        }

        /// <summary>
        ///     Grows the row pool and shows/hides rows so the visible set matches the roster.
        /// </summary>
        /// <remarks>
        ///     Rows are POOLED AND TOGGLED, not destroyed. <c>Object.Destroy</c> is deferred to the end
        ///     of the frame, so a roster that shrank and then grew within one frame would render two
        ///     rows for the same member — the pool would have forgotten the old row while its
        ///     GameObject was still alive and in the layout. Measured: after setting 3 members then 2,
        ///     the content still held 3 <c>Member_</c> children. Toggling also stops a changing roster
        ///     from allocating and discarding ~19 GameObjects per row on every refresh.
        /// </remarks>
        private void RebuildRows()
        {
            if (_listContent == null) return;

            while (_rows.Count < _members.Count) _rows.Add(BuildRow());

            for (var i = 0; i < _rows.Count; i++)
            {
                var view = _rows[i];
                if (view.Root == null) continue;

                var shouldShow = i < _members.Count;
                if (view.Root.gameObject.activeSelf != shouldShow)
                    view.Root.gameObject.SetActive(shouldShow);
            }

            // Inactive children are skipped by the layout group, so the empty-state label does not
            // occupy a row while members exist even though it sits earlier in the hierarchy.
            if (_emptyText != null) _emptyText.gameObject.SetActive(_members.Count == 0);

            // RefreshValues is the caller's job — SetMembers always runs it after this.
        }

        /// <summary>Builds a blank row template. All content is written by <see cref="RefreshValues" />.</summary>
        private OverviewRowView BuildRow()
        {
            var row = CreateRowContainer(_listContent, "MemberRow", CellHeight);
            var background = JobsTabUIPrimitives.AddImage(row, RowColor, null);
            background.raycastTarget = false;

            var view = new OverviewRowView
            {
                Root = row,
                Background = background,
                Name = CreateCell(row, string.Empty, new Color(0.90f, 0.88f, 0.80f, 1f), FontStyles.Bold,
                    CellHeight, NameColumnWidth, TextAlignmentOptions.MidlineLeft)
            };

            CreateSpacer(row, ColumnGutter);

            view.AttributeCells = new TMP_Text[AttributeColumns.Length];
            for (var i = 0; i < AttributeColumns.Length; i++)
                view.AttributeCells[i] = CreateCell(row, "-", AttributeTint, FontStyles.Bold, CellHeight);

            CreateSpacer(row, TierGap);

            view.SkillCells = new TMP_Text[SkillColumns.Length];
            for (var i = 0; i < SkillColumns.Length; i++)
                view.SkillCells[i] = CreateCell(row, "-", SkillTint, FontStyles.Bold, CellHeight);

            return view;
        }

        private void RefreshValues()
        {
            for (var i = 0; i < _members.Count && i < _rows.Count; i++)
            {
                var view = _rows[i];
                var member = _members[i];

                // Named here rather than at build time so the pool can serve any roster and the
                // hierarchy still reads clearly while debugging.
                if (view.Root != null) view.Root.name = "Member_" + member.DisplayName;

                // Striping is applied on refresh, not at build time, because a pooled row changes
                // position (and therefore parity) as the roster above it grows or shrinks.
                if (view.Background != null)
                    view.Background.color = i % 2 == 0 ? RowColor : RowAlternateColor;

                if (view.Name != null) view.Name.text = member.DisplayName;

                if (view.AttributeCells != null)
                    for (var c = 0; c < view.AttributeCells.Length && c < AttributeColumns.Length; c++)
                        if (view.AttributeCells[c] != null)
                            view.AttributeCells[c].text = member.GetLevel(AttributeColumns[c]).ToString();

                if (view.SkillCells != null)
                    for (var c = 0; c < view.SkillCells.Length && c < SkillColumns.Length; c++)
                        if (view.SkillCells[c] != null)
                            view.SkillCells[c].text = member.GetLevel(SkillColumns[c]).ToString();
            }
        }

        private RectTransform CreateRowContainer(RectTransform parent, string name, float height)
        {
            var row = JobsTabUIPrimitives.CreateRect(name, parent);
            var layout = row.gameObject.AddComponent<HorizontalLayoutGroup>();
            layout.spacing = RowSpacing;
            layout.padding = new RectOffset(2, 2, 0, 0);
            layout.childControlWidth = false;
            layout.childControlHeight = true;
            layout.childForceExpandWidth = false;
            layout.childForceExpandHeight = false;
            layout.childAlignment = TextAnchor.MiddleLeft;

            var rowLayout = row.gameObject.AddComponent<LayoutElement>();
            rowLayout.preferredHeight = height;
            rowLayout.minHeight = height;
            return row;
        }

        private TMP_Text CreateCell(RectTransform parent, string text, Color color, FontStyles style, float height)
        {
            return CreateCell(parent, text, color, style, height, CellWidth, TextAlignmentOptions.Center);
        }

        private TMP_Text CreateCell(
            RectTransform parent,
            string text,
            Color color,
            FontStyles style,
            float height,
            float width,
            TextAlignmentOptions alignment)
        {
            var cell = JobsTabUIPrimitives.CreateRect("Cell", parent);
            var layout = cell.gameObject.AddComponent<LayoutElement>();
            layout.minWidth = width;
            layout.preferredWidth = width;
            layout.flexibleWidth = 0f;
            layout.preferredHeight = height;

            var label = JobsTabUIPrimitives.CreateText(cell, text, 13f, color, style, alignment, _fontAsset);
            JobsTabUIPrimitives.Stretch(label.rectTransform, Vector2.zero, Vector2.one, new Vector2(2f, 0f),
                new Vector2(-2f, 0f));
            return label;
        }

        private static void CreateSpacer(RectTransform parent, float width)
        {
            var spacer = JobsTabUIPrimitives.CreateRect("Spacer", parent);
            var layout = spacer.gameObject.AddComponent<LayoutElement>();
            layout.minWidth = width;
            layout.preferredWidth = width;
            layout.flexibleWidth = 0f;
        }
    }
}
