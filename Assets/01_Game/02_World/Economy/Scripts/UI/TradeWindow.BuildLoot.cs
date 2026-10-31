// Loot chrome: the same window with one widened stock panel, no prices, no cash rows,
// and a blank plate + live "Take all" because the sheet has no take-all button.
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace Zombera.World.Economy.UI
{
    public sealed partial class TradeWindow
    {
        private void BuildLootChrome()
        {
            _lootPanel = MakeImage("LootPanel", _root, "Trade_Window_Medium", PanelColor);
            Place(_lootPanel.rectTransform, TradeWindowLayout.LootPanelX, TradeWindowLayout.LootPanelY,
                TradeWindowLayout.LootPanelW, TradeWindowLayout.LootPanelH);
            _lootHeader = MakeImage("LootHeader", _root, "Trade_Bar_Header_A", HeaderColor);
            Place(_lootHeader.rectTransform, TradeWindowLayout.LootHeaderX, TradeWindowLayout.LootHeaderY,
                TradeWindowLayout.LootHeaderW, TradeWindowLayout.LootHeaderH);
            _lootHeading = MakeText("LootHeading", _root, "THEIR ITEMS", 18f,
                TextAlignmentOptions.Left, TextColor, true);
            Place(_lootHeading.rectTransform, TradeWindowLayout.LootHeadingX,
                TradeWindowLayout.LootHeadingY, TradeWindowLayout.LootHeadingW,
                TradeWindowLayout.LootHeadingH);
            _lootCount = MakeText("LootCount", _root, string.Empty, 15f,
                TextAlignmentOptions.Right, DimTextColor, false);
            Place(_lootCount.rectTransform, TradeWindowLayout.LootCountX, TradeWindowLayout.LootCountY,
                TradeWindowLayout.LootCountW, TradeWindowLayout.LootCountH);

            _lootScrollbar = MakeImage("LootScrollbar", _root, "Trade_Scrollbar_A", HeaderColor);
            Place(_lootScrollbar.rectTransform, TradeWindowLayout.LootScrollbarX,
                TradeWindowLayout.LootScrollbarY, TradeWindowLayout.LootScrollbarW,
                TradeWindowLayout.LootScrollbarH);
            _lootScrollThumb = MakeImage("LootScrollThumb", _root, "Trade_ScrollThumb_Red", ButtonColor);
            Place(_lootScrollThumb.rectTransform, TradeWindowLayout.LootScrollThumbX,
                TradeWindowLayout.LootScrollThumbY, TradeWindowLayout.LootScrollThumbW,
                TradeWindowLayout.LootScrollThumbH);

            // Blank plate + live text: the sheet has no Take-all sprite.
            _takeAll = MakeButton("TakeAll", _root, "Trade_Bar_Plate_Long", ButtonColor);
            Place((RectTransform)_takeAll.transform, TradeWindowLayout.TakeAllPlateX,
                TradeWindowLayout.TakeAllPlateY, TradeWindowLayout.TakeAllPlateW,
                TradeWindowLayout.TakeAllPlateH);
            _takeAllImage = (Image)_takeAll.targetGraphic;
            _takeAll.onClick.AddListener(OnTakeAll);
            _takeAllText = MakeText("TakeAllText", _takeAll.transform, "Take all", 20f,
                TextAlignmentOptions.Center, TextColor, true);
            PlaceChild(_takeAllText.rectTransform,
                TradeWindowLayout.TakeAllTextX - TradeWindowLayout.TakeAllPlateX,
                TradeWindowLayout.TakeAllTextY - TradeWindowLayout.TakeAllPlateY,
                TradeWindowLayout.TakeAllTextW, TradeWindowLayout.TakeAllTextH);
        }
    }
}
