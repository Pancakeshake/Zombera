// Scope: the NPC dialogue overlay. A WorldHUDController partial because MakeRect/MakeText/CreatePopupButton
// are private static there (PLAN 2 cannot build this from a standalone class). Built once, then reused.
using TMPro;
using UnityEngine;
using UnityEngine.UI;
using Zombera.Social;

namespace Zombera.UI
{
    public sealed partial class WorldHUDController
    {
        private const float PanelWidth = 720f;
        private const float PanelHeight = 348f;
        private const float PanelBottomMargin = 168f;
        private const int PanelOptionSlots = 8;

        private GameObject _npcPanelRoot;
        private TextMeshProUGUI _npcPanelHeader;
        private TextMeshProUGUI _npcPanelSubHeader;
        private TextMeshProUGUI _npcPanelLine;
        private TextMeshProUGUI _npcPanelStage;
        private readonly Button[] _npcOptionButtons = new Button[PanelOptionSlots];
        private readonly TextMeshProUGUI[] _npcOptionLabels = new TextMeshProUGUI[PanelOptionSlots];
        private readonly TextMeshProUGUI[] _npcOptionChips = new TextMeshProUGUI[PanelOptionSlots];
        private Image _npcTrustFill;
        private Image _npcFearFill;
        private Image _npcMoodFill;

        private NpcConversation _shownConversation;
        private int _shownTimesTalked = -1;
        private string _shownLine;
        private bool _npcPanelVisible;

        /// <summary>Called by <see cref="NpcDialogueInputGuard" /> while a conversation is open (and once on close).</summary>
        public void TickNpcDialoguePanel()
        {
            var service = NpcDialogueService.Instance;
            var conversation = service != null ? service.Active : null;
            var open = conversation != null && conversation.IsOpen;

            if (!open)
            {
                HideNpcDialoguePanel();
                return;
            }

            if (_npcPanelRoot == null && !BuildNpcDialoguePanel()) return;

            _npcPanelRoot.SetActive(true);
            _npcPanelVisible = true;

            if (ReferenceEquals(conversation, _shownConversation)
                && conversation.State.TimesTalked == _shownTimesTalked
                && string.Equals(conversation.NpcLine, _shownLine))
            {
                return;
            }

            RefreshNpcDialoguePanel(conversation);
        }

        private bool BuildNpcDialoguePanel()
        {
            var parent = panelsRoot != null ? panelsRoot : _canvas != null ? _canvas.transform as RectTransform : null;
            if (parent == null) return false;

            var root = MakeRect("NpcDialoguePanel", parent);
            root.anchorMin = new Vector2(0.5f, 0f);
            root.anchorMax = new Vector2(0.5f, 0f);
            root.pivot = new Vector2(0.5f, 0f);
            root.anchoredPosition = new Vector2(0f, PanelBottomMargin);
            root.sizeDelta = new Vector2(PanelWidth, PanelHeight);

            var background = root.gameObject.AddComponent<Image>();
            background.color = new Color(0.06f, 0.09f, 0.12f, 0.94f);

            _npcPanelHeader = MakeText("Header", root, string.Empty, 24f);
            AnchorHeader(_npcPanelHeader.rectTransform, -14f);
            _npcPanelSubHeader = MakeText("SubHeader", root, string.Empty, 15f);
            AnchorHeader(_npcPanelSubHeader.rectTransform, -44f);
            _npcPanelSubHeader.color = new Color(0.70f, 0.78f, 0.84f, 1f);

            _npcPanelStage = MakeText("Stage", root, string.Empty, 14f);
            _npcPanelStage.rectTransform.anchorMin = new Vector2(1f, 1f);
            _npcPanelStage.rectTransform.anchorMax = new Vector2(1f, 1f);
            _npcPanelStage.rectTransform.pivot = new Vector2(1f, 1f);
            _npcPanelStage.rectTransform.anchoredPosition = new Vector2(-14f, -14f);
            _npcPanelStage.rectTransform.sizeDelta = new Vector2(160f, 22f);
            _npcPanelStage.alignment = TextAlignmentOptions.Right;

            _npcPanelLine = MakeText("NpcLine", root, string.Empty, 18f);
            _npcPanelLine.rectTransform.anchorMin = new Vector2(0f, 1f);
            _npcPanelLine.rectTransform.anchorMax = new Vector2(1f, 1f);
            _npcPanelLine.rectTransform.pivot = new Vector2(0.5f, 1f);
            _npcPanelLine.rectTransform.offsetMin = new Vector2(14f, -122f);
            _npcPanelLine.rectTransform.offsetMax = new Vector2(-14f, -74f);
            _npcPanelLine.textWrappingMode = TMPro.TextWrappingModes.Normal;

            BuildNpcOptionButtons(root);
            BuildNpcBars(root);

            var leave = CreatePopupButton("Leave", root, "Leave");
            var leaveRect = leave.GetComponent<RectTransform>();
            leaveRect.anchorMin = new Vector2(1f, 0f);
            leaveRect.anchorMax = new Vector2(1f, 0f);
            leaveRect.pivot = new Vector2(1f, 0f);
            leaveRect.anchoredPosition = new Vector2(-14f, 12f);
            leaveRect.sizeDelta = new Vector2(96f, 30f);
            leave.onClick.AddListener(OnNpcLeaveClicked);

            _npcPanelRoot = root.gameObject;
            root.gameObject.SetActive(false);
            return true;
        }

        private void BuildNpcOptionButtons(RectTransform root)
        {
            for (var i = 0; i < PanelOptionSlots; i++)
            {
                var column = i % 2;
                var row = i / 2;
                var button = CreatePopupButton("Option" + i, root, string.Empty);
                var rect = button.GetComponent<RectTransform>();
                rect.anchorMin = new Vector2(0f, 1f);
                rect.anchorMax = new Vector2(0f, 1f);
                rect.pivot = new Vector2(0f, 1f);
                rect.anchoredPosition = new Vector2(14f + column * 350f, -128f - row * 38f);
                rect.sizeDelta = new Vector2(340f, 32f);

                var index = i;
                button.onClick.AddListener(() => OnNpcOptionClicked(index));

                var labels = button.GetComponentsInChildren<TextMeshProUGUI>(true);
                _npcOptionLabels[i] = labels.Length > 0 ? labels[0] : null;

                var chip = MakeText("Chance", rect, string.Empty, 12f);
                chip.alignment = TextAlignmentOptions.Right;
                chip.color = new Color(0.86f, 0.88f, 0.62f, 1f);
                chip.rectTransform.anchorMin = new Vector2(1f, 0f);
                chip.rectTransform.anchorMax = new Vector2(1f, 1f);
                chip.rectTransform.pivot = new Vector2(1f, 0.5f);
                chip.rectTransform.offsetMin = new Vector2(-110f, 0f);
                chip.rectTransform.offsetMax = new Vector2(-8f, 0f);
                _npcOptionChips[i] = chip;

                _npcOptionButtons[i] = button;
            }
        }

        private void BuildNpcBars(RectTransform root)
        {
            _npcTrustFill = MakeNpcBar(root, "Trust", 0f, new Color(0.42f, 0.78f, 0.52f, 1f));
            _npcFearFill = MakeNpcBar(root, "Fear", 200f, new Color(0.82f, 0.52f, 0.32f, 1f));
            _npcMoodFill = MakeNpcBar(root, "Mood", 400f, new Color(0.46f, 0.66f, 0.86f, 1f));
        }

        private static Image MakeNpcBar(RectTransform root, string label, float x, Color colour)
        {
            var caption = MakeText(label + "Label", root, label, 11f);
            caption.rectTransform.anchorMin = new Vector2(0f, 0f);
            caption.rectTransform.anchorMax = new Vector2(0f, 0f);
            caption.rectTransform.pivot = new Vector2(0f, 1f);
            caption.rectTransform.anchoredPosition = new Vector2(14f + x, 56f);
            caption.rectTransform.sizeDelta = new Vector2(44f, 14f);

            var track = MakeRect(label + "Track", root);
            track.anchorMin = new Vector2(0f, 0f);
            track.anchorMax = new Vector2(0f, 0f);
            track.pivot = new Vector2(0f, 1f);
            track.anchoredPosition = new Vector2(58f + x, 56f);
            track.sizeDelta = new Vector2(120f, 8f);
            var trackImage = track.gameObject.AddComponent<Image>();
            trackImage.color = new Color(0.16f, 0.20f, 0.24f, 1f);

            var fillRect = MakeRect(label + "Fill", track);
            fillRect.anchorMin = Vector2.zero;
            fillRect.anchorMax = Vector2.one;
            fillRect.offsetMin = Vector2.zero;
            fillRect.offsetMax = Vector2.zero;
            var fill = fillRect.gameObject.AddComponent<Image>();
            fill.color = colour;
            fill.type = Image.Type.Filled;
            fill.fillMethod = Image.FillMethod.Horizontal;
            return fill;
        }

        private static void AnchorHeader(RectTransform rect, float y)
        {
            rect.anchorMin = new Vector2(0f, 1f);
            rect.anchorMax = new Vector2(1f, 1f);
            rect.pivot = new Vector2(0f, 1f);
            rect.offsetMin = new Vector2(14f, y - 26f);
            rect.offsetMax = new Vector2(-14f, y);
        }

        private void RefreshNpcDialoguePanel(NpcConversation conversation)
        {
            _shownConversation = conversation;
            _shownTimesTalked = conversation.State.TimesTalked;
            _shownLine = conversation.NpcLine;

            var profile = conversation.Profile;
            var state = conversation.State;
            _npcPanelHeader.text = state.KnownName
                ? (profile.FirstName + " " + profile.LastName)
                : profile.Occupation;
            _npcPanelSubHeader.text = profile.Occupation + " · " + profile.HomePlace;
            _npcPanelStage.text = SocialEnumText.Stage(state.Stage);
            _npcPanelLine.text = conversation.NpcLine;

            _npcTrustFill.fillAmount = NormalizeBar(state.Trust, -100, 100);
            _npcFearFill.fillAmount = NormalizeBar(state.Fear, 0, 100);
            _npcMoodFill.fillAmount = NormalizeBar(state.Mood, -100, 100);

            var negotiation = conversation.Talker != null && conversation.Talker.Stats != null
                ? conversation.Talker.Stats.GetStatValue(Zombera.Characters.UnitStatKey.Negotiation)
                : 1;

            for (var i = 0; i < PanelOptionSlots; i++)
            {
                var slot = _npcOptionButtons[i];
                if (slot == null) continue;

                var hasOption = i < conversation.OptionCount;
                slot.gameObject.SetActive(hasOption);
                if (!hasOption) continue;

                var view = conversation.OptionAt(i);
                var locked = view.Lock != SocialLockReason.None;
                slot.interactable = !locked;

                if (_npcOptionLabels[i] != null)
                {
                    _npcOptionLabels[i].text = view.Definition.Label;
                    _npcOptionLabels[i].alpha = locked ? 0.45f : 1f;
                }

                if (_npcOptionChips[i] == null) continue;
                _npcOptionChips[i].text = locked
                    ? SocialEnumText.LockReason(view.Lock)
                    : NpcConversation.DescribeChance(view.Chance, negotiation);
                _npcOptionChips[i].color = locked
                    ? new Color(0.92f, 0.62f, 0.52f, 1f)
                    : new Color(0.86f, 0.88f, 0.62f, 1f);
            }
        }

        private static float NormalizeBar(int value, int min, int max)
        {
            return Mathf.Clamp01((value - min) / (float)(max - min));
        }

        private void OnNpcOptionClicked(int index)
        {
            var conversation = NpcDialogueService.Instance != null ? NpcDialogueService.Instance.Active : null;
            if (conversation == null || !conversation.IsOpen) return;

            conversation.Choose(index);
            if (conversation.IsOpen) TickNpcDialoguePanel();
            else HideNpcDialoguePanel();
        }

        private void OnNpcLeaveClicked()
        {
            var service = NpcDialogueService.Instance;
            if (service != null) service.Close();
            HideNpcDialoguePanel();
        }

        private void HideNpcDialoguePanel()
        {
            if (!_npcPanelVisible) return;

            _npcPanelVisible = false;
            _shownConversation = null;
            _shownTimesTalked = -1;
            _shownLine = null;
            if (_npcPanelRoot != null) _npcPanelRoot.SetActive(false);
        }
    }
}
