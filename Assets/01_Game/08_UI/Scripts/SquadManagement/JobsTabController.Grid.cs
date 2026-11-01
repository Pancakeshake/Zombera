// Jobs tab shell: title bar, 11-column header, scrolling row viewport and the shared tooltip.
using TMPro;
using UnityEngine;
using UnityEngine.UI;
using Zombera.Characters.Work;
using Zombera.Jobs;
using Zombera.Jobs.Presentation;

namespace Zombera.UI.SquadManagement
{
    public sealed partial class JobsTabController
    {
        private void BuildShell()
        {
            _shell = JobsTabUIPrimitives.CreateRect("JobsGrid", _hostRoot);
            JobsTabUIPrimitives.Stretch(_shell, Vector2.zero, Vector2.one, Vector2.zero, Vector2.zero);

            _titleRoot = JobsTabUIPrimitives.CreateRect("TitleBar", _shell);
            PlaceInShell(_titleRoot, _grid.TitleBar);
            BuildTitleBar();

            _headerRoot = JobsTabUIPrimitives.CreateRect("ColumnHeader", _shell);
            PlaceInShell(_headerRoot, _grid.HeaderRow);
            BuildColumnHeaders();

            BuildRowViewport();
            BuildPostsPanel();
            BuildTooltip();
        }

        private void BuildTitleBar()
        {
            MakePanel(_titleRoot, PanelMid);

            var title = MakeText(_titleRoot, "Title", "JOBS", 22f, TextPrimary, FontStyles.Bold,
                TextAlignmentOptions.MidlineLeft);
            PlaceInShell(title.rectTransform, _grid.TitleLabel);

            _modeNumbersImage = MakeClickable(
                CreatePlaced("ModeNumbers", _titleRoot, _grid.ModeNumbers),
                AccentGreen,
                () => SetModeForAll(PriorityMode.Numbers));
            _modeNumbersText = AddButtonLabel(_modeNumbersImage.rectTransform, "NUMBERS", 11f);

            _modeSimpleImage = MakeClickable(
                CreatePlaced("ModeSimple", _titleRoot, _grid.ModeSimple),
                new Color(0.22f, 0.22f, 0.20f, 1f),
                () => SetModeForAll(PriorityMode.Simple));
            _modeSimpleText = AddButtonLabel(_modeSimpleImage.rectTransform, "SIMPLE", 11f);

            _postureImage = MakePanel(CreatePlaced("Posture", _titleRoot, _grid.PostureBadge),
                new Color(0.22f, 0.26f, 0.21f, 1f));
            _postureText = MakeText(_postureImage.rectTransform, "PostureText", "POSTURE CALM", 11f, TextPrimary,
                FontStyles.Bold, TextAlignmentOptions.Center);
            JobsTabUIPrimitives.Stretch(_postureText.rectTransform, Vector2.zero, Vector2.one,
                new Vector2(4f, 0f), new Vector2(-4f, 0f));

            // The interim Alert/Wary icons sit before the live posture text, which stays as the fallback.
            _postureIcon = JobsTabUIPrimitives.AddImage(
                JobsTabUIPrimitives.CreateRect("PostureIcon", _postureImage.rectTransform), Color.white, null);
            var postureIconRect = _postureIcon.rectTransform;
            postureIconRect.anchorMin = new Vector2(0f, 0.5f);
            postureIconRect.anchorMax = new Vector2(0f, 0.5f);
            postureIconRect.pivot = new Vector2(0f, 0.5f);
            postureIconRect.sizeDelta = new Vector2(14f, 14f);
            postureIconRect.anchoredPosition = new Vector2(6f, 0f);
            _postureIcon.preserveAspect = true;
            _postureIcon.raycastTarget = false;
            _postureIcon.gameObject.SetActive(false);

            _quietImage = MakeClickable(
                CreatePlaced("QuietHours", _titleRoot, _grid.QuietHoursToggle),
                new Color(0.22f, 0.22f, 0.20f, 1f),
                ToggleQuietHours);
            _quietText = AddButtonLabel(_quietImage.rectTransform, "QUIET HOURS: OFF", 11f);

            _summaryText = MakeText(_titleRoot, "OpenJobs", string.Empty, 12f, TextMuted, FontStyles.Normal,
                TextAlignmentOptions.MidlineLeft);
            PlaceInShell(_summaryText.rectTransform, _grid.OpenJobSummary);

            var paused = MakeText(_titleRoot, "PausedHint",
                "time paused — the clock will not advance while this tab is open", 11f,
                new Color(0.80f, 0.62f, 0.34f, 1f), FontStyles.Normal, TextAlignmentOptions.MidlineRight);
            PlaceInShell(paused.rectTransform, _grid.PausedHint);
        }

        private void BuildColumnHeaders()
        {
            MakePanel(_headerRoot, PanelDark);

            var member = MakeText(_headerRoot, "MemberLabel", "MEMBER", 12f, TextMuted, FontStyles.Bold,
                TextAlignmentOptions.MidlineLeft);
            PlaceInShell(member.rectTransform, _grid.MemberLabel);

            for (var column = 0; column < JobColumns.Count; column++)
            {
                var cell = CreatePlaced("Header_" + ColumnGlyphs[column], _headerRoot, _grid.ColumnHeaders[column]);
                MakePanel(cell, new Color(0.19f, 0.19f, 0.18f, 1f));

                var glyphRoot = JobsTabUIPrimitives.CreateRect("Glyph", cell);
                JobsTabUIPrimitives.Stretch(glyphRoot, new Vector2(0f, 0.35f), new Vector2(1f, 1f),
                    Vector2.zero, Vector2.zero);
                var sprite = _headerIconSprites[column];
                if (sprite != null)
                {
                    var icon = JobsTabUIPrimitives.AddImage(glyphRoot, Color.white, sprite);
                    icon.type = Image.Type.Simple;
                    icon.preserveAspect = true;
                }
                else
                {
                    var glyph = MakeText(glyphRoot, "GlyphText", ColumnGlyphs[column], 13f, TextPrimary,
                        FontStyles.Bold, TextAlignmentOptions.Center);
                    JobsTabUIPrimitives.Stretch(glyph.rectTransform, Vector2.zero, Vector2.one,
                        Vector2.zero, Vector2.zero);
                }

                _headerCounts[column] = MakeText(cell, "Count", string.Empty, 10f,
                    new Color(0.78f, 0.76f, 0.62f, 1f), FontStyles.Normal, TextAlignmentOptions.BottomRight);
                JobsTabUIPrimitives.Stretch(_headerCounts[column].rectTransform, new Vector2(0f, 0f),
                    new Vector2(1f, 0.38f), new Vector2(2f, 0f), new Vector2(-4f, -1f));
            }
        }

        private void BuildRowViewport()
        {
            _scrollViewport = JobsTabUIPrimitives.CreateRect("RowViewport", _shell);
            PlaceInShell(_scrollViewport, _grid.RowViewport);
            var background = JobsTabUIPrimitives.AddImage(_scrollViewport, new Color(0.10f, 0.10f, 0.09f, 0.35f), null);
            background.raycastTarget = true;

            var mask = _scrollViewport.gameObject.AddComponent<Mask>();
            mask.showMaskGraphic = false;

            _scrollContent = JobsTabUIPrimitives.CreateRect("Rows", _scrollViewport);
            _scrollContent.anchorMin = new Vector2(0f, 1f);
            _scrollContent.anchorMax = new Vector2(1f, 1f);
            _scrollContent.pivot = new Vector2(0.5f, 1f);
            _scrollContent.offsetMin = Vector2.zero;
            _scrollContent.offsetMax = Vector2.zero;
            _scrollContent.sizeDelta = new Vector2(0f, 100f);

            var scroll = _scrollViewport.gameObject.AddComponent<ScrollRect>();
            scroll.horizontal = false;
            scroll.vertical = true;
            scroll.movementType = ScrollRect.MovementType.Clamped;
            scroll.scrollSensitivity = 32f;
            scroll.viewport = _scrollViewport;
            scroll.content = _scrollContent;
        }

        private void BuildTooltip()
        {
            _tooltipRoot = JobsTabUIPrimitives.CreateRect("CellTooltip", _shell);
            _tooltipRoot.anchorMin = new Vector2(0.45f, 0.004f);
            _tooltipRoot.anchorMax = new Vector2(0.995f, 0.045f);
            _tooltipRoot.offsetMin = Vector2.zero;
            _tooltipRoot.offsetMax = Vector2.zero;
            JobsTabUIPrimitives.AddImage(_tooltipRoot, new Color(0.08f, 0.08f, 0.07f, 0.96f), _panelSprite);

            _tooltipText = MakeText(_tooltipRoot, "TooltipText", string.Empty, 11f, TextPrimary, FontStyles.Normal,
                TextAlignmentOptions.Center);
            JobsTabUIPrimitives.Stretch(_tooltipText.rectTransform, Vector2.zero, Vector2.one,
                new Vector2(6f, 0f), new Vector2(-6f, 0f));
            _tooltipRoot.gameObject.SetActive(false);
        }

        private RectTransform CreatePlaced(string name, RectTransform parent, in LayoutRect area)
        {
            var rect = JobsTabUIPrimitives.CreateRect(name, parent);
            PlaceInShell(rect, in area);
            return rect;
        }

        internal TMP_Text MakeText(
            RectTransform parent,
            string name,
            string text,
            float size,
            Color color,
            FontStyles style,
            TextAlignmentOptions alignment)
        {
            var label = JobsTabUIPrimitives.CreateText(parent, text, size, color, style, alignment, _fontAsset);
            label.gameObject.name = name;
            return label;
        }

        internal Image MakePanel(RectTransform parent, Color color)
        {
            var image = JobsTabUIPrimitives.AddImage(parent, color, _panelSprite);
            image.type = Image.Type.Sliced;
            return image;
        }

        internal Image MakeClickable(RectTransform parent, Color color, System.Action onClick)
        {
            var image = MakePanel(parent, color);
            if (onClick != null)
            {
                var button = parent.gameObject.AddComponent<Button>();
                button.targetGraphic = image;
                button.onClick.AddListener(() => onClick());
            }

            return image;
        }

        private TMP_Text AddButtonLabel(RectTransform parent, string label, float size)
        {
            var text = MakeText(parent, "Label", label, size, Color.white, FontStyles.Bold, TextAlignmentOptions.Center);
            JobsTabUIPrimitives.Stretch(text.rectTransform, Vector2.zero, Vector2.one,
                new Vector2(3f, 0f), new Vector2(-3f, 0f));
            return text;
        }

        private void SetModeForAll(PriorityMode mode)
        {
            if (_workManager == null)
            {
                return;
            }

            for (var i = 0; i < _roster.Count; i++)
            {
                if (_workManager.GetMode(_roster[i].WorkerId) != mode)
                {
                    _workManager.SetMode(_roster[i].WorkerId, mode);
                }
            }

            RefreshModeButtons();
            RefreshAllCells();
        }

        private void ToggleQuietHours()
        {
            if (_workManager == null)
            {
                return;
            }

            _workManager.SetQuietHours(!_workManager.QuietHours);
            RefreshTitleBar();
        }

        internal void ShowCellTooltip(long workerId, int column)
        {
            if (_tooltipRoot == null || _tooltipText == null)
            {
                return;
            }

            var label = WorkManager.ColumnLabelAt(column);
            _tooltipText.text = (label ?? "This column") + " unavailable: " +
                                "the member is missing the required tool or minimum skill level.";
            _tooltipRoot.gameObject.SetActive(true);
        }

        internal void HideCellTooltip()
        {
            if (_tooltipRoot != null)
            {
                _tooltipRoot.gameObject.SetActive(false);
            }
        }
    }
}
