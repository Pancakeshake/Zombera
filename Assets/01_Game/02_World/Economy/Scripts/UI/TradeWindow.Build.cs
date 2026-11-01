// Builds the E3d trade window once: outer chrome, the two 4x3 panels, cash rows,
// the balance lock, divider/status strip and the baked-text CANCEL / CONFIRM TRADE.
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace Zombera.World.Economy.UI
{
    public sealed partial class TradeWindow
    {
        private static readonly Color ScrimColor = new Color(0f, 0f, 0f, 0.55f);
        private static readonly Color PanelColor = new Color(0.09f, 0.10f, 0.11f, 0.98f);
        private static readonly Color HeaderColor = new Color(0.15f, 0.17f, 0.19f, 0.98f);
        private static readonly Color SlotColor = new Color(0.16f, 0.18f, 0.20f, 0.95f);
        private static readonly Color ChipColor = new Color(0.05f, 0.06f, 0.07f, 0.92f);
        private static readonly Color HotColor = new Color(0.70f, 0.20f, 0.16f, 1f);
        private static readonly Color ButtonColor = new Color(0.20f, 0.26f, 0.31f, 1f);
        private static readonly Color CoinColor = new Color(0.88f, 0.64f, 0.16f, 1f);
        private static readonly Color TextColor = new Color(0.94f, 0.92f, 0.90f, 1f);
        private static readonly Color DimTextColor = new Color(0.68f, 0.66f, 0.64f, 1f);
        private static readonly Color DisabledTint = new Color(0.45f, 0.45f, 0.45f, 1f);
        private static readonly Color BarTemplate = new Color(0.22f, 0.10f, 0.04f, 1f);

        private Canvas _canvas;
        private RectTransform _root;
        private Image _panel;
        private Image _titleFrame;
        private TextMeshProUGUI _title;
        private Button _close;

        private Image _yoursPanel;
        private Image _yoursHeader;
        private TextMeshProUGUI _yoursTitle;
        private Image _yoursCoin;
        private TextMeshProUGUI _yoursTotal;
        private Image _theirsPanel;
        private Image _theirsHeader;
        private TextMeshProUGUI _theirsTitle;
        private Image _theirsCoin;
        private TextMeshProUGUI _theirsTotal;
        private Image _scrollbar;
        private Image _scrollThumb;
        private Image _swap;

        private Image _playerCashPlate;
        private TextMeshProUGUI _playerCashAmount;
        private Button _playerCashAdd;
        private Button _playerMinus;
        private Image _npcCashPlate;
        private TextMeshProUGUI _npcCashAmount;
        private Button _npcCashAdd;
        private Button _npcMinus;

        private Button _lock;
        private Image _lockImage;
        private Image _divider;
        private TextMeshProUGUI _balance;
        private TextMeshProUGUI _goods;
        private Button _cancel;
        private Image _cancelImage;
        private TextMeshProUGUI _cancelLabel;
        private Button _confirm;
        private Image _confirmImage;
        private TextMeshProUGUI _confirmLabel;
        private Image _barterBar;
        private TextMeshProUGUI _barterLabel;

        private Image _lootPanel;
        private Image _lootHeader;
        private TextMeshProUGUI _lootHeading;
        private TextMeshProUGUI _lootCount;
        private Image _lootScrollbar;
        private Image _lootScrollThumb;
        private Button _takeAll;
        private Image _takeAllImage;
        private TextMeshProUGUI _takeAllText;

        private Image _hoverCard;
        private Image _hoverIcon;
        private TextMeshProUGUI _hoverName;
        private TextMeshProUGUI _hoverDetail;

        private void EnsureBuilt()
        {
            if (_built) return;
            _built = true;
            BuildWindow();
        }

        private void BuildWindow()
        {
            BuildCanvas();
            BuildChrome();
            BuildTradePanels();
            BuildCashRows();
            BuildStatus();
            BuildActionButtons();
            BuildBarterBar();
            BuildLootChrome();
            BuildGrids();
            BuildHoverCard();
            ApplyModeLayout(false);
            SetVisible(false);
        }

        private void BuildCanvas()
        {
            var canvasGo = new GameObject(
                "~TradeWindowCanvas",
                typeof(RectTransform),
                typeof(Canvas),
                typeof(CanvasScaler),
                typeof(GraphicRaycaster));
            canvasGo.transform.SetParent(transform, false);
            canvasGo.layer = 5;

            _canvas = canvasGo.GetComponent<Canvas>();
            _canvas.renderMode = RenderMode.ScreenSpaceOverlay;
            _canvas.sortingOrder = 500;

            var scaler = canvasGo.GetComponent<CanvasScaler>();
            scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
            scaler.referenceResolution = new Vector2(TradeWindowLayout.DesignWidth, TradeWindowLayout.DesignHeight);
            scaler.matchWidthOrHeight = 0.5f;
            // Expand guarantees the whole 1672x940 design area fits; 0.5 clips the panel's right edge
            // on narrow aspect ratios (e.g. 1038x638 gives a canvas only ~1599 wide).
            scaler.screenMatchMode = CanvasScaler.ScreenMatchMode.Expand;

            _root = MakeRect("Root", canvasGo.transform);
            Stretch(_root);

            var scrim = MakeImage("Scrim", _root, string.Empty, ScrimColor);
            scrim.raycastTarget = true;
            Stretch(scrim.rectTransform);
        }

        private void BuildChrome()
        {
            _panel = MakeImage("Panel", _root, "Trade_Window_Large", PanelColor);
            Place(_panel.rectTransform, TradeWindowLayout.TradePanelX, TradeWindowLayout.TradePanelY,
                TradeWindowLayout.TradePanelW, TradeWindowLayout.TradePanelH);

            _titleFrame = MakeImage("TitleFrame", _root, "Trade_Frame_Title_L", HeaderColor);
            Place(_titleFrame.rectTransform, TradeWindowLayout.TitleFrameX, TradeWindowLayout.TitleFrameY,
                TradeWindowLayout.TitleFrameW, TradeWindowLayout.TitleFrameH);

            // The title frame is blank art, so "TRADE" is live text.
            _title = MakeText("Title", _root, "TRADE", 24f, TextAlignmentOptions.Left, TextColor, true);
            Place(_title.rectTransform, TradeWindowLayout.TitleX, TradeWindowLayout.TitleY,
                TradeWindowLayout.TitleW, TradeWindowLayout.TitleH);

            // Trade_Btn_Close_Red has a baked X: no live glyph on top.
            _close = MakeButton("Close", _root, "Trade_Btn_Close_Red", ButtonColor);
            Place((RectTransform)_close.transform, TradeWindowLayout.CloseX, TradeWindowLayout.CloseY,
                TradeWindowLayout.CloseW, TradeWindowLayout.CloseH);
            _close.onClick.AddListener(OnCancel);
        }

        private void BuildTradePanels()
        {
            _yoursPanel = MakeImage("YoursPanel", _root, "Trade_Window_Medium", PanelColor);
            Place(_yoursPanel.rectTransform, TradeWindowLayout.YoursPanelX, TradeWindowLayout.YoursPanelY,
                TradeWindowLayout.YoursPanelW, TradeWindowLayout.YoursPanelH);
            _yoursHeader = MakeImage("YoursHeader", _root, "Trade_Bar_Header_A", HeaderColor);
            Place(_yoursHeader.rectTransform, TradeWindowLayout.YoursHeaderX, TradeWindowLayout.YoursHeaderY,
                TradeWindowLayout.YoursHeaderW, TradeWindowLayout.YoursHeaderH);
            _yoursTitle = MakeText("YoursTitle", _root, "YOUR ITEMS", 18f,
                TextAlignmentOptions.Left, TextColor, true);
            Place(_yoursTitle.rectTransform, TradeWindowLayout.YoursTitleX, TradeWindowLayout.YoursTitleY,
                TradeWindowLayout.YoursTitleW, TradeWindowLayout.YoursTitleH);
            _yoursCoin = MakeImage("YoursCoin", _root, "Trade_Dot_Yellow", CoinColor);
            Place(_yoursCoin.rectTransform, TradeWindowLayout.YoursCoinX, TradeWindowLayout.YoursCoinY,
                TradeWindowLayout.YoursCoinW, TradeWindowLayout.YoursCoinH);
            _yoursTotal = MakeText("YoursTotal", _root, "$0", 17f,
                TextAlignmentOptions.Right, TextColor, true);
            Place(_yoursTotal.rectTransform, TradeWindowLayout.YoursTotalX, TradeWindowLayout.YoursTotalY,
                TradeWindowLayout.YoursTotalW, TradeWindowLayout.YoursTotalH);

            _theirsPanel = MakeImage("TheirsPanel", _root, "Trade_Window_Medium", PanelColor);
            Place(_theirsPanel.rectTransform, TradeWindowLayout.TheirsPanelX, TradeWindowLayout.TheirsPanelY,
                TradeWindowLayout.TheirsPanelW, TradeWindowLayout.TheirsPanelH);
            _theirsHeader = MakeImage("TheirsHeader", _root, "Trade_Bar_Header_B", HeaderColor);
            Place(_theirsHeader.rectTransform, TradeWindowLayout.TheirsHeaderX, TradeWindowLayout.TheirsHeaderY,
                TradeWindowLayout.TheirsHeaderW, TradeWindowLayout.TheirsHeaderH);
            _theirsTitle = MakeText("TheirsTitle", _root, "THEIR ITEMS", 18f,
                TextAlignmentOptions.Left, TextColor, true);
            Place(_theirsTitle.rectTransform, TradeWindowLayout.TheirsTitleX, TradeWindowLayout.TheirsTitleY,
                TradeWindowLayout.TheirsTitleW, TradeWindowLayout.TheirsTitleH);
            _theirsCoin = MakeImage("TheirsCoin", _root, "Trade_Dot_Yellow", CoinColor);
            Place(_theirsCoin.rectTransform, TradeWindowLayout.TheirsCoinX, TradeWindowLayout.TheirsCoinY,
                TradeWindowLayout.TheirsCoinW, TradeWindowLayout.TheirsCoinH);
            _theirsTotal = MakeText("TheirsTotal", _root, "$0", 17f,
                TextAlignmentOptions.Right, TextColor, true);
            Place(_theirsTotal.rectTransform, TradeWindowLayout.TheirsTotalX, TradeWindowLayout.TheirsTotalY,
                TradeWindowLayout.TheirsTotalW, TradeWindowLayout.TheirsTotalH);

            _scrollbar = MakeImage("Scrollbar", _root, "Trade_Scrollbar_A", HeaderColor);
            Place(_scrollbar.rectTransform, TradeWindowLayout.ScrollbarX, TradeWindowLayout.ScrollbarY,
                TradeWindowLayout.ScrollbarW, TradeWindowLayout.ScrollbarH);
            _scrollThumb = MakeImage("ScrollThumb", _root, "Trade_ScrollThumb_Red", ButtonColor);
            Place(_scrollThumb.rectTransform, TradeWindowLayout.ScrollThumbX, TradeWindowLayout.ScrollThumbY,
                TradeWindowLayout.ScrollThumbW, TradeWindowLayout.ScrollThumbH);

            _swap = MakeImage("Swap", _root, "Trade_Btn_Swap", DimTextColor);
            Place(_swap.rectTransform, TradeWindowLayout.SwapX, TradeWindowLayout.SwapY,
                TradeWindowLayout.SwapW, TradeWindowLayout.SwapH);

            var scrollRelay = _root.gameObject.AddComponent<SlotScrollRelay>();
            scrollRelay.Owner = this;
        }

        private void BuildCashRows()
        {
            // The blank field carries the money glyph and the + button in its art, so
            // neither is drawn separately; the field itself is the + click target.
            _playerCashPlate = MakeImage("PlayerCashPlate", _root, "Trade_CashField_Add_Large_Blank", PanelColor);
            Place(_playerCashPlate.rectTransform, TradeWindowLayout.PlayerCashPlateX,
                TradeWindowLayout.PlayerCashPlateY, TradeWindowLayout.PlayerCashPlateW,
                TradeWindowLayout.PlayerCashPlateH);
            _playerCashPlate.raycastTarget = true;
            _playerCashAdd = _playerCashPlate.gameObject.AddComponent<Button>();
            _playerCashAdd.targetGraphic = _playerCashPlate;
            _playerCashAdd.onClick.AddListener(() => OnCashStep(0, 1));
            _playerCashAmount = MakeText("PlayerCashAmount", _playerCashPlate.transform, "0", 20f,
                TextAlignmentOptions.Left, TextColor, true);
            PlaceChild(_playerCashAmount.rectTransform,
                TradeWindowLayout.PlayerCashAmountX - TradeWindowLayout.PlayerCashPlateX,
                TradeWindowLayout.PlayerCashAmountY - TradeWindowLayout.PlayerCashPlateY,
                TradeWindowLayout.PlayerCashAmountW, TradeWindowLayout.PlayerCashAmountH);
            _playerMinus = MakeButton("PlayerMinus", _root, "Trade_Btn_Minus_Red", ButtonColor);
            Place((RectTransform)_playerMinus.transform, TradeWindowLayout.PlayerMinusX,
                TradeWindowLayout.PlayerMinusY, TradeWindowLayout.PlayerMinusW,
                TradeWindowLayout.PlayerMinusH);
            _playerMinus.onClick.AddListener(() => OnCashStep(0, -1));

            _npcCashPlate = MakeImage("NpcCashPlate", _root, "Trade_CashField_Add_Large_Blank", PanelColor);
            Place(_npcCashPlate.rectTransform, TradeWindowLayout.NpcCashPlateX,
                TradeWindowLayout.NpcCashPlateY, TradeWindowLayout.NpcCashPlateW,
                TradeWindowLayout.NpcCashPlateH);
            _npcCashPlate.raycastTarget = true;
            _npcCashAdd = _npcCashPlate.gameObject.AddComponent<Button>();
            _npcCashAdd.targetGraphic = _npcCashPlate;
            _npcCashAdd.onClick.AddListener(() => OnCashStep(1, 1));
            _npcCashAmount = MakeText("NpcCashAmount", _npcCashPlate.transform, "0", 20f,
                TextAlignmentOptions.Left, TextColor, true);
            PlaceChild(_npcCashAmount.rectTransform,
                TradeWindowLayout.NpcCashAmountX - TradeWindowLayout.NpcCashPlateX,
                TradeWindowLayout.NpcCashAmountY - TradeWindowLayout.NpcCashPlateY,
                TradeWindowLayout.NpcCashAmountW, TradeWindowLayout.NpcCashAmountH);
            _npcMinus = MakeButton("NpcMinus", _root, "Trade_Btn_Minus_Red", ButtonColor);
            Place((RectTransform)_npcMinus.transform, TradeWindowLayout.NpcMinusX,
                TradeWindowLayout.NpcMinusY, TradeWindowLayout.NpcMinusW, TradeWindowLayout.NpcMinusH);
            _npcMinus.onClick.AddListener(() => OnCashStep(1, -1));

            // Lock between the cash rows = "balance it".
            _lock = MakeButton("Lock", _root, "Trade_Btn_Lock", ButtonColor);
            Place((RectTransform)_lock.transform, TradeWindowLayout.LockX, TradeWindowLayout.LockY,
                TradeWindowLayout.LockW, TradeWindowLayout.LockH);
            _lockImage = (Image)_lock.targetGraphic;
            _lock.onClick.AddListener(OnBalance);
        }

        private void BuildStatus()
        {
            _divider = MakeImage("Divider", _root, "Trade_Divider_Long", HeaderColor);
            Place(_divider.rectTransform, TradeWindowLayout.DividerX, TradeWindowLayout.DividerY,
                TradeWindowLayout.DividerW, TradeWindowLayout.DividerH);

            _balance = MakeText("Balance", _root, "Even trade", 15f,
                TextAlignmentOptions.Center, TextColor, true);
            Place(_balance.rectTransform, TradeWindowLayout.BalanceX, TradeWindowLayout.BalanceY,
                TradeWindowLayout.BalanceW, TradeWindowLayout.BalanceH);

            _goods = MakeText("Goods", _root, string.Empty, 10f,
                TextAlignmentOptions.Center, DimTextColor, false);
            Place(_goods.rectTransform, TradeWindowLayout.GoodsX, TradeWindowLayout.GoodsY,
                TradeWindowLayout.GoodsW, TradeWindowLayout.GoodsH);
        }

        private void BuildActionButtons()
        {
            // Both sprites carry baked labels: no live text over the sprite, but the plain-colour fallback needs it.
            _cancel = MakeButton("Cancel", _root, "Trade_Btn_Cancel", ButtonColor);
            Place((RectTransform)_cancel.transform, TradeWindowLayout.CancelX, TradeWindowLayout.CancelY,
                TradeWindowLayout.CancelW, TradeWindowLayout.CancelH);
            _cancelImage = (Image)_cancel.targetGraphic;
            _cancel.onClick.AddListener(OnCancel);
            _cancelLabel = MakeText("CancelLabel", _cancel.transform, "CANCEL", 16f,
                TextAlignmentOptions.Center, TextColor, true);
            Stretch(_cancelLabel.rectTransform);
            _cancelLabel.gameObject.SetActive(GetSprite("Trade_Btn_Cancel") == null);

            _confirm = MakeButton("Confirm", _root, "Trade_Btn_ConfirmTrade_Red", ButtonColor);
            Place((RectTransform)_confirm.transform, TradeWindowLayout.ConfirmX, TradeWindowLayout.ConfirmY,
                TradeWindowLayout.ConfirmW, TradeWindowLayout.ConfirmH);
            _confirmImage = (Image)_confirm.targetGraphic;
            _confirm.onClick.AddListener(OnAccept);
            _confirmLabel = MakeText("ConfirmLabel", _confirm.transform, "CONFIRM TRADE", 18f,
                TextAlignmentOptions.Center, TextColor, true);
            Stretch(_confirmLabel.rectTransform);
            _confirmLabel.gameObject.SetActive(GetSprite("Trade_Btn_ConfirmTrade_Red") == null);
        }

        private void BuildBarterBar()
        {
            _barterBar = MakeImage("BarterBar", _root, "Trade_Hazard_Strip", BarTemplate);
            Place(_barterBar.rectTransform, TradeWindowLayout.BarterX, TradeWindowLayout.BarterY,
                TradeWindowLayout.BarterW, TradeWindowLayout.BarterH);
            _barterBar.gameObject.SetActive(false);

            _barterLabel = MakeText("BarterLabel", _barterBar.transform,
                "Barter only \u2014 cash is worthless here", 14f,
                TextAlignmentOptions.Center, TextColor, true);
            PlaceChild(_barterLabel.rectTransform, TradeWindowLayout.BarterTextDX,
                TradeWindowLayout.BarterTextDY, TradeWindowLayout.BarterTextW,
                TradeWindowLayout.BarterTextH);
            _barterLabel.gameObject.SetActive(false);
        }

        private TextMeshProUGUI MakeText(
            string name,
            Transform parent,
            string text,
            float size,
            TextAlignmentOptions align,
            Color color,
            bool bold)
        {
            var rect = MakeRect(name, parent);
            var label = rect.gameObject.AddComponent<TextMeshProUGUI>();
            label.text = text;
            label.fontSize = size;
            label.alignment = align;
            label.color = color;
            label.fontStyle = bold ? FontStyles.Bold : FontStyles.Normal;
            label.textWrappingMode = TextWrappingModes.NoWrap;
            label.overflowMode = TextOverflowModes.Ellipsis;
            label.raycastTarget = false;
            return label;
        }

        private Button MakeButton(string name, Transform parent, string spriteName, Color fallback)
        {
            var image = MakeImage(name, parent, spriteName, fallback);
            image.raycastTarget = true;
            var button = image.gameObject.AddComponent<Button>();
            button.targetGraphic = image;
            return button;
        }

        private static RectTransform MakeRect(string name, Transform parent)
        {
            var go = new GameObject(name, typeof(RectTransform));
            go.transform.SetParent(parent, false);
            return go.GetComponent<RectTransform>();
        }

        private static void Place(RectTransform rect, float x, float y, float width, float height)
        {
            rect.anchorMin = new Vector2(0f, 1f);
            rect.anchorMax = new Vector2(0f, 1f);
            rect.pivot = new Vector2(0f, 1f);
            rect.anchoredPosition = new Vector2(x, -y);
            rect.sizeDelta = new Vector2(width, height);
        }

        private static void PlaceChild(RectTransform rect, float x, float y, float width, float height)
        {
            rect.anchorMin = new Vector2(0f, 1f);
            rect.anchorMax = new Vector2(0f, 1f);
            rect.pivot = new Vector2(0f, 1f);
            rect.anchoredPosition = new Vector2(x, -y);
            rect.sizeDelta = new Vector2(width, height);
        }

        private static void Stretch(RectTransform rect)
        {
            rect.anchorMin = Vector2.zero;
            rect.anchorMax = Vector2.one;
            rect.pivot = new Vector2(0.5f, 0.5f);
            rect.anchoredPosition = Vector2.zero;
            rect.sizeDelta = Vector2.zero;
        }

        private static void Show(Component component, bool visible)
        {
            if (component != null) component.gameObject.SetActive(visible);
        }
    }
}
