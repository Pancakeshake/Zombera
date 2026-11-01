// Jobs tab: a members x 11-column priority grid with per-row tools, a 24-hour schedule strip and a
// Posts & patrols section. The panel shell is prefab-authored; this controller builds the content inside
// TabContent and refreshes existing cells instead of rebuilding them. Split across .Grid, .Rows,
// .Schedule, .Posts and .Refresh partials.
using System.Collections.Generic;
using TMPro;
using UnityEngine;
using UnityEngine.UI;
using Zombera.Characters.Work;
using Zombera.Jobs;
using Zombera.Jobs.Presentation;

namespace Zombera.UI.SquadManagement
{
    public sealed partial class JobsTabController : MonoBehaviour
    {
        private const float DynamicRefreshSeconds = 0.5f;

        private static readonly Color PanelDark = new(0.13f, 0.13f, 0.12f, 0.98f);
        private static readonly Color PanelMid = new(0.16f, 0.16f, 0.15f, 0.98f);
        private static readonly Color AccentGreen = new(0.36f, 0.58f, 0.30f, 1f);
        private static readonly Color AccentGreenBright = new(0.42f, 0.72f, 0.34f, 1f);
        internal static readonly Color TextPrimary = new(0.94f, 0.90f, 0.78f, 1f);
        internal static readonly Color TextMuted = new(0.68f, 0.65f, 0.58f, 1f);

        private static readonly Color RowBackground = new(0.17f, 0.17f, 0.16f, 0.96f);
        private static readonly Color RowBackgroundAlt = new(0.14f, 0.14f, 0.13f, 0.96f);
        private static readonly Color ChipOff = new(0.34f, 0.33f, 0.30f, 0.40f);
        private static readonly Color ChipP1 = new(0.74f, 0.26f, 0.19f, 1f);
        private static readonly Color ChipP2 = new(0.82f, 0.50f, 0.18f, 1f);
        private static readonly Color ChipP3 = new(0.34f, 0.58f, 0.28f, 1f);
        private static readonly Color ChipP4 = new(0.30f, 0.42f, 0.54f, 1f);
        private static readonly Color DimFactor = new(0.45f, 0.45f, 0.45f, 1f);

        private static readonly Color ScheduleAny = new(0.34f, 0.38f, 0.30f, 1f);
        private static readonly Color ScheduleWork = new(0.36f, 0.68f, 0.32f, 1f);
        private static readonly Color ScheduleFree = new(0.24f, 0.24f, 0.22f, 1f);
        private static readonly Color ScheduleSleep = new(0.28f, 0.38f, 0.66f, 1f);
        private static readonly Color SkillBarBack = new(0.10f, 0.10f, 0.09f, 0.85f);

        private static readonly string[] ColumnGlyphs = { "GD", "PT", "MD", "CN", "RP", "LS", "CR", "CK", "HL", "SC", "FM" };
        private static readonly string[] LeashLabels = { "BASE", "NEARBY", "ANYWHERE" };

        [SerializeField] private Sprite[] _columnGlyphSprites;
        [SerializeField] private Sprite _chipSprite;

        // The same serialized-sprite route the rest of the HUD uses. Entries are matched by sprite.name,
        // so a binder can put every §13.6 stand-in here without depending on array order.
        [SerializeField] private Sprite[] _jobIconSprites;

        private readonly List<UiRosterMember> _roster = new();
        private readonly List<UiRosterMember> _rosterScratch = new();
        private readonly List<RowView> _rows = new();
        private readonly TMP_Text[] _headerCounts = new TMP_Text[JobColumns.Count];
        private readonly int[] _lastCounts = new int[JobColumns.Count];
        private readonly int[] _shownHeaderCounts = new int[JobColumns.Count];
        private readonly System.Text.StringBuilder _summaryBuilder = new(96);

        private WorkManager _workManager;
        private TMP_FontAsset _fontAsset;
        private RectTransform _hostRoot;
        private RectTransform _shell;
        private RectTransform _titleRoot;
        private RectTransform _headerRoot;
        private RectTransform _scrollViewport;
        private RectTransform _scrollContent;
        private RectTransform _postsRoot;
        private RectTransform _tooltipRoot;
        private TMP_Text _summaryText;
        private TMP_Text _modeNumbersText;
        private TMP_Text _modeSimpleText;
        private TMP_Text _postureText;
        private TMP_Text _quietText;
        private TMP_Text _tooltipText;
        private Image _modeNumbersImage;
        private Image _modeSimpleImage;
        private Image _quietImage;
        private Image _postureImage;
        private Image _postureIcon;
        private Sprite _panelSprite;
        private Sprite _slotSprite;
        private Sprite _chipIconSprite;
        private Sprite _postureAlertSprite;
        private Sprite _postureWarySprite;
        private Sprite _badgeOnOrdersSprite;
        private Sprite _badgeBlockedSprite;
        private JobsTabIconResolver _iconResolver;
        private readonly Sprite[] _headerIconSprites = new Sprite[JobColumns.Count];
        private float _postureIconInset;
        private float _badgeIconInset;
        private JobsGridLayoutResult _grid;
        private SchedulePaintStroke _stroke;
        private int _strokeRow = -1;
        private int _expandedRow = -1;
        private float _refreshTimer;
        private bool _built;
        private bool _countsInitialized;
        private bool _headerCountsInitialized;

        public void Build(RectTransform host, TMP_FontAsset font, Sprite panelBackground, Sprite slotBackground)
        {
            _hostRoot = host;
            _fontAsset = font;
            _panelSprite = panelBackground;
            _slotSprite = slotBackground;

            EnsureRuntimeReferences();
            ResolveIcons();
            JobsTabUIPrimitives.ClearChildren(_hostRoot);
            _grid = JobsGridLayout.Compute(0, JobsGridLayout.DefaultPanel, -1);
            BuildShell();
            _built = true;
            _refreshTimer = 0f;
            if (_workManager != null)
            {
                _workManager.Changed -= HandleWorkManagerChanged;
                _workManager.Changed += HandleWorkManagerChanged;
            }

            RefreshFromRuntime();
        }

        public void RefreshFromRuntime()
        {
            EnsureRuntimeReferences();
            if (!_built || _hostRoot == null)
            {
                return;
            }

            _workManager?.RefreshRosterFromSquad();
            if (RefreshRosterBuffer() || _grid == null || _grid.MemberCount != _roster.Count)
            {
                RebuildGrid();
                return;
            }

            RefreshDynamic();
        }

        private void OnEnable()
        {
            EnsureRuntimeReferences();
            if (_workManager != null)
            {
                _workManager.Changed -= HandleWorkManagerChanged;
                _workManager.Changed += HandleWorkManagerChanged;
            }

            BindPostRegistry();
            RefreshPostsList();
        }

        private void OnDisable()
        {
            if (_workManager != null)
            {
                _workManager.Changed -= HandleWorkManagerChanged;
            }

            UnbindPostRegistry();
            CancelPaintStroke();
        }

        private void Update()
        {
            if (!_built)
            {
                return;
            }

            TrackPaintStroke();
            _refreshTimer -= Time.unscaledDeltaTime;
            if (_refreshTimer > 0f)
            {
                return;
            }

            _refreshTimer = DynamicRefreshSeconds;
            RefreshDynamic();
        }

        private void HandleWorkManagerChanged()
        {
            if (!_built)
            {
                return;
            }

            if (RefreshRosterBuffer() || _grid == null || _grid.MemberCount != _roster.Count)
            {
                RebuildGrid();
                return;
            }

            RefreshDynamic();
        }

        private void EnsureRuntimeReferences()
        {
            if (_workManager == null)
            {
                _workManager = WorkManager.Instance;
            }
        }

        /// <summary>
        ///     Resolves every named stand-in once per Build. Header sprites keep an explicitly serialized
        ///     <see cref="_columnGlyphSprites" /> entry first, so an existing prefab binding still wins.
        /// </summary>
        private void ResolveIcons()
        {
            _iconResolver ??= new JobsTabIconResolver(_jobIconSprites);

            for (var column = 0; column < JobColumns.Count; column++)
            {
                var bound = _columnGlyphSprites != null && column < _columnGlyphSprites.Length
                    ? _columnGlyphSprites[column]
                    : null;
                _headerIconSprites[column] = bound != null
                    ? bound
                    : _iconResolver.Resolve(JobsTabIconNames.ColumnAt(column));
            }

            _chipIconSprite = _chipSprite != null ? _chipSprite : _iconResolver.Resolve(JobsTabIconNames.Chip);
            _postureAlertSprite = _iconResolver.Resolve(JobsTabIconNames.PostureAlert);
            _postureWarySprite = _iconResolver.Resolve(JobsTabIconNames.PostureWary);
            _badgeOnOrdersSprite = _iconResolver.Resolve(JobsTabIconNames.BadgeOnOrders);
            _badgeBlockedSprite = _iconResolver.Resolve(JobsTabIconNames.BadgeBlocked);

            _postureIconInset = _postureAlertSprite != null || _postureWarySprite != null ? 24f : 4f;
            _badgeIconInset = _badgeOnOrdersSprite != null || _badgeBlockedSprite != null ? 16f : 0f;
        }

        private bool RefreshRosterBuffer()
        {
            if (_workManager == null)
            {
                return false;
            }

            _workManager.CopyRoster(_rosterScratch);
            if (SameRoster(_roster, _rosterScratch))
            {
                return false;
            }

            _roster.Clear();
            _roster.AddRange(_rosterScratch);
            return true;
        }

        private static bool SameRoster(List<UiRosterMember> left, List<UiRosterMember> right)
        {
            if (left.Count != right.Count)
            {
                return false;
            }

            for (var i = 0; i < left.Count; i++)
            {
                if (left[i].WorkerId != right[i].WorkerId ||
                    left[i].IsLeader != right[i].IsLeader ||
                    !string.Equals(left[i].Name, right[i].Name))
                {
                    return false;
                }
            }

            return true;
        }

        private void RebuildGrid()
        {
            if (_scrollContent == null)
            {
                return;
            }

            _grid = JobsGridLayout.Compute(_roster.Count, JobsGridLayout.DefaultPanel, _expandedRow);
            _expandedRow = _grid.ExpandedRow;
            JobsTabUIPrimitives.ClearChildren(_scrollContent);
            _rows.Clear();
            for (var i = 0; i < _grid.Rows.Length && i < _roster.Count; i++)
            {
                _rows.Add(BuildRow(_grid.Rows[i], _roster[i]));
            }

            UpdateScrollContentHeight();
            RefreshDynamic();
        }

        private void UpdateScrollContentHeight()
        {
            if (_grid == null || _scrollContent == null || _scrollViewport == null)
            {
                return;
            }

            var viewportHeight = _scrollViewport.rect.height;
            var scale = _grid.ScrollContentHeight / Mathf.Max(1f, _grid.RowViewport.H);
            if (viewportHeight <= 0f && _hostRoot != null)
            {
                viewportHeight = _hostRoot.rect.height * (_grid.RowViewport.H / _grid.Panel.H);
            }

            var target = Mathf.Max(1f, viewportHeight * scale);
            if (!Mathf.Approximately(_scrollContent.sizeDelta.y, target))
            {
                _scrollContent.SetSizeWithCurrentAnchors(RectTransform.Axis.Vertical, target);
            }        }

        private static void Place(
            RectTransform rect,
            in LayoutRect area,
            float originX,
            float originY,
            float spanWidth,
            float spanHeight)
        {
            var x0 = (area.X - originX) / spanWidth;
            var x1 = (area.Right - originX) / spanWidth;
            var y0 = (area.Y - originY) / spanHeight;
            var y1 = (area.Bottom - originY) / spanHeight;
            rect.anchorMin = new Vector2(x0, 1f - y1);
            rect.anchorMax = new Vector2(x1, 1f - y0);
            rect.offsetMin = Vector2.zero;
            rect.offsetMax = Vector2.zero;
        }

        private void PlaceInShell(RectTransform rect, in LayoutRect area)
        {
            Place(rect, in area, _grid.Panel.X, _grid.Panel.Y, _grid.Panel.W, _grid.Panel.H);
        }

        private void PlaceInRows(RectTransform rect, in LayoutRect area)
        {
            Place(rect, in area, _grid.RowViewport.X, _grid.RowViewport.Y,
                _grid.RowViewport.W, _grid.ScrollContentHeight);
        }

        private void CancelPaintStroke()
        {
            if (_stroke == null || !_stroke.IsActive)
            {
                return;
            }

            _stroke.Cancel();
            var row = RowAt(_strokeRow);
            if (row != null)
            {
                RefreshScheduleColors(row);
            }

            _strokeRow = -1;
        }

        private RowView RowAt(int index) => index >= 0 && index < _rows.Count ? _rows[index] : null;
    }
}
