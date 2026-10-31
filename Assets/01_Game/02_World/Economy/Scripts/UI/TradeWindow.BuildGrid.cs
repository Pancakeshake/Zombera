// Builds the 4x3 offer/stock grids and the 9x4 loot grid, and lays them out from the
// generated prototype metrics. Slot contents are live text only; the frame art is Trade_.
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace Zombera.World.Economy.UI
{
    public sealed partial class TradeWindow
    {
        private sealed class SlotView
        {
            public RectTransform Frame;
            public Image FrameImage;
            public Image Selection;
            public TextMeshProUGUI Name;
            public TextMeshProUGUI Qty;
            public Image PriceChip;
            public TextMeshProUGUI Price;
            public Image HotChip;
            public TextMeshProUGUI Hot;
        }

        private struct SlotMetrics
        {
            public float X;
            public float Y;
            public float W;
            public float H;
            public float ColStep;
            public float RowStep;
            public float NameDx;
            public float NameDy;
            public float NameW;
            public float NameH;
            public float QtyDx;
            public float QtyDy;
            public float QtyW;
            public float QtyH;
            public float ChipDx;
            public float ChipDy;
            public float ChipW;
            public float ChipH;
            public float PriceDx;
            public float PriceDy;
            public float PriceW;
            public float PriceH;
            public float HotDx;
            public float HotDy;
            public float HotW;
            public float HotH;
            public float NameSize;
            public float QtySize;
            public float PriceSize;
            public float HotSize;
        }

        private static readonly string[] SlotSprites =
        {
            "Trade_ItemSlot_02", "Trade_ItemSlot_03", "Trade_ItemSlot_04", "Trade_ItemSlot_05",
            "Trade_ItemSlot_06", "Trade_ItemSlot_07", "Trade_ItemSlot_08", "Trade_ItemSlot_09",
            "Trade_ItemSlot_10", "Trade_ItemSlot_11", "Trade_ItemSlot_12", "Trade_ItemSlot_13",
            "Trade_ItemSlot_14", "Trade_ItemSlot_15", "Trade_ItemSlot_16", "Trade_ItemSlot_17",
            "Trade_ItemSlot_18",
        };

        private readonly SlotView[] _yoursSlots = new SlotView[TradeWindowLayout.GridSlots];
        private readonly SlotView[] _theirsSlots = new SlotView[TradeWindowLayout.GridSlots];
        private readonly SlotView[] _lootSlots = new SlotView[TradeWindowLayout.LootSlots];
        private int _layoutMode = -1;

        private void BuildGrids()
        {
            BuildGrid(_yoursSlots, 0);
            BuildGrid(_theirsSlots, 1);
            BuildGrid(_lootSlots, 2);
        }

        private void BuildGrid(SlotView[] slots, int side)
        {
            for (var i = 0; i < slots.Length; i++)
            {
                slots[i] = CreateSlot(i, side);
            }
        }

        private SlotView CreateSlot(int index, int side)
        {
            var view = new SlotView();
            var spriteName = SlotSprites[index % SlotSprites.Length];
            view.FrameImage = MakeImage("Slot" + index, _root, spriteName, SlotColor);
            view.FrameImage.raycastTarget = true;
            view.Frame = view.FrameImage.rectTransform;

            var relay = view.FrameImage.gameObject.AddComponent<SlotClickRelay>();
            relay.Owner = this;
            relay.Side = side;
            relay.Index = index;
            var hover = view.FrameImage.gameObject.AddComponent<SlotHoverRelay>();
            hover.Owner = this;
            hover.Side = side;
            hover.Index = index;

            view.Selection = MakeImage("Selected", view.Frame, "Trade_ItemSlot_Frame_Red", HotColor);
            PlaceChild(view.Selection.rectTransform, -3f, -3f, 78f, 78f);
            view.Name = MakeText("Name", view.Frame, string.Empty, 10f,
                TextAlignmentOptions.Center, TextColor, false);
            view.Qty = MakeText("Qty", view.Frame, string.Empty, 11f,
                TextAlignmentOptions.Right, TextColor, true);
            view.PriceChip = MakeImage("PriceChip", view.Frame, string.Empty, ChipColor);
            view.Price = MakeText("Price", view.Frame, string.Empty, 10f,
                TextAlignmentOptions.Center, TextColor, true);
            view.HotChip = MakeImage("HotChip", view.Frame, string.Empty, HotColor);
            view.Hot = MakeText("Hot", view.Frame, "Hot", 8f,
                TextAlignmentOptions.Center, TextColor, true);
            HideChildren(view);
            return view;
        }

        private static void HideChildren(SlotView view)
        {
            Show(view.Selection, false);
            Show(view.Name, false);
            Show(view.Qty, false);
            Show(view.PriceChip, false);
            Show(view.Price, false);
            Show(view.HotChip, false);
            Show(view.Hot, false);
        }

        private static SlotMetrics TradeMetrics(bool yours)
        {
            if (yours)
            {
                return new SlotMetrics
                {
                    X = TradeWindowLayout.YoursX, Y = TradeWindowLayout.YoursY,
                    W = TradeWindowLayout.YoursW, H = TradeWindowLayout.YoursH,
                    ColStep = TradeWindowLayout.YoursColStep, RowStep = TradeWindowLayout.YoursRowStep,
                    NameDx = TradeWindowLayout.YoursNameDX, NameDy = TradeWindowLayout.YoursNameDY,
                    NameW = TradeWindowLayout.YoursNameW, NameH = TradeWindowLayout.YoursNameH,
                    QtyDx = TradeWindowLayout.YoursQtyDX, QtyDy = TradeWindowLayout.YoursQtyDY,
                    QtyW = TradeWindowLayout.YoursQtyW, QtyH = TradeWindowLayout.YoursQtyH,
                    ChipDx = TradeWindowLayout.YoursChipDX, ChipDy = TradeWindowLayout.YoursChipDY,
                    ChipW = TradeWindowLayout.YoursChipW, ChipH = TradeWindowLayout.YoursChipH,
                    PriceDx = TradeWindowLayout.YoursPriceDX, PriceDy = TradeWindowLayout.YoursPriceDY,
                    PriceW = TradeWindowLayout.YoursPriceW, PriceH = TradeWindowLayout.YoursPriceH,
                    HotDx = TradeWindowLayout.TheirsHotChipDX, HotDy = TradeWindowLayout.TheirsHotChipDY,
                    HotW = TradeWindowLayout.TheirsHotChipW, HotH = TradeWindowLayout.TheirsHotChipH,
                    NameSize = 10f, QtySize = 11f, PriceSize = 10f, HotSize = 8f,
                };
            }

            return new SlotMetrics
            {
                X = TradeWindowLayout.TheirsX, Y = TradeWindowLayout.TheirsY,
                W = TradeWindowLayout.TheirsW, H = TradeWindowLayout.TheirsH,
                ColStep = TradeWindowLayout.TheirsColStep, RowStep = TradeWindowLayout.TheirsRowStep,
                NameDx = TradeWindowLayout.TheirsNameDX, NameDy = TradeWindowLayout.TheirsNameDY,
                NameW = TradeWindowLayout.TheirsNameW, NameH = TradeWindowLayout.TheirsNameH,
                QtyDx = TradeWindowLayout.TheirsQtyDX, QtyDy = TradeWindowLayout.TheirsQtyDY,
                QtyW = TradeWindowLayout.TheirsQtyW, QtyH = TradeWindowLayout.TheirsQtyH,
                ChipDx = TradeWindowLayout.TheirsChipDX, ChipDy = TradeWindowLayout.TheirsChipDY,
                ChipW = TradeWindowLayout.TheirsChipW, ChipH = TradeWindowLayout.TheirsChipH,
                PriceDx = TradeWindowLayout.TheirsPriceDX, PriceDy = TradeWindowLayout.TheirsPriceDY,
                PriceW = TradeWindowLayout.TheirsPriceW, PriceH = TradeWindowLayout.TheirsPriceH,
                HotDx = TradeWindowLayout.TheirsHotChipDX, HotDy = TradeWindowLayout.TheirsHotChipDY,
                HotW = TradeWindowLayout.TheirsHotChipW, HotH = TradeWindowLayout.TheirsHotChipH,
                NameSize = 10f, QtySize = 11f, PriceSize = 10f, HotSize = 8f,
            };
        }

        private static SlotMetrics LootMetrics()
        {
            return new SlotMetrics
            {
                X = TradeWindowLayout.LootX, Y = TradeWindowLayout.LootY,
                W = TradeWindowLayout.LootW, H = TradeWindowLayout.LootH,
                ColStep = TradeWindowLayout.LootColStep, RowStep = TradeWindowLayout.LootRowStep,
                NameDx = TradeWindowLayout.LootNameDX, NameDy = TradeWindowLayout.LootNameDY,
                NameW = TradeWindowLayout.LootNameW, NameH = TradeWindowLayout.LootNameH,
                QtyDx = TradeWindowLayout.LootQtyDX, QtyDy = TradeWindowLayout.LootQtyDY,
                QtyW = TradeWindowLayout.LootQtyW, QtyH = TradeWindowLayout.LootQtyH,
                HotDx = TradeWindowLayout.LootHotChipDX, HotDy = TradeWindowLayout.LootHotChipDY,
                HotW = TradeWindowLayout.LootHotChipW, HotH = TradeWindowLayout.LootHotChipH,
                NameSize = 10f, QtySize = 11f, PriceSize = 10f, HotSize = 8f,
            };
        }

        private static void LayoutGrid(SlotView[] slots, in SlotMetrics metrics)
        {
            for (var i = 0; i < slots.Length; i++)
            {
                var slot = slots[i];
                var x = metrics.X + (i % TradeWindowLayout.GridCols) * metrics.ColStep;
                var y = metrics.Y + (i / TradeWindowLayout.GridCols) * metrics.RowStep;
                Place(slot.Frame, x, y, metrics.W, metrics.H);
                PlaceChild(slot.Selection.rectTransform, -3f, -3f, 78f, 78f);
                PlaceChild(slot.Name.rectTransform, metrics.NameDx, metrics.NameDy,
                    metrics.NameW, metrics.NameH);
                PlaceChild(slot.Qty.rectTransform, metrics.QtyDx, metrics.QtyDy,
                    metrics.QtyW, metrics.QtyH);
                PlaceChild(slot.PriceChip.rectTransform, metrics.ChipDx, metrics.ChipDy,
                    metrics.ChipW, metrics.ChipH);
                PlaceChild(slot.Price.rectTransform, metrics.PriceDx, metrics.PriceDy,
                    metrics.PriceW, metrics.PriceH);
                PlaceChild(slot.HotChip.rectTransform, metrics.HotDx, metrics.HotDy,
                    metrics.HotW, metrics.HotH);
                PlaceChild(slot.Hot.rectTransform, metrics.HotDx, metrics.HotDy,
                    metrics.HotW, metrics.HotH);
                slot.Name.fontSize = metrics.NameSize;
                slot.Qty.fontSize = metrics.QtySize;
                slot.Price.fontSize = metrics.PriceSize;
                slot.Hot.fontSize = metrics.HotSize;
            }
        }

        private static void LayoutLootGrid(SlotView[] slots)
        {
            var metrics = LootMetrics();
            for (var i = 0; i < slots.Length; i++)
            {
                var slot = slots[i];
                var x = metrics.X + (i % TradeWindowLayout.LootCols) * metrics.ColStep;
                var y = metrics.Y + (i / TradeWindowLayout.LootCols) * metrics.RowStep;
                Place(slot.Frame, x, y, metrics.W, metrics.H);
                PlaceChild(slot.Selection.rectTransform, -3f, -3f, 74f, 74f);
                PlaceChild(slot.Name.rectTransform, metrics.NameDx, metrics.NameDy,
                    metrics.NameW, metrics.NameH);
                PlaceChild(slot.Qty.rectTransform, metrics.QtyDx, metrics.QtyDy,
                    metrics.QtyW, metrics.QtyH);
                PlaceChild(slot.HotChip.rectTransform, metrics.HotDx, metrics.HotDy,
                    metrics.HotW, metrics.HotH);
                PlaceChild(slot.Hot.rectTransform, metrics.HotDx, metrics.HotDy,
                    metrics.HotW, metrics.HotH);
                slot.Name.fontSize = metrics.NameSize;
                slot.Qty.fontSize = metrics.QtySize;
                slot.Hot.fontSize = metrics.HotSize;
            }
        }

        private void ApplyModeLayout(bool loot)
        {
            Show(_yoursPanel, !loot);
            Show(_yoursHeader, !loot);
            Show(_yoursTitle, !loot);
            Show(_yoursCoin, !loot);
            Show(_yoursTotal, !loot);
            Show(_theirsPanel, !loot);
            Show(_theirsHeader, !loot);
            Show(_theirsTitle, !loot);
            Show(_theirsCoin, !loot);
            Show(_theirsTotal, !loot);
            Show(_scrollbar, !loot);
            Show(_scrollThumb, !loot);
            Show(_swap, !loot);
            Show(_playerCashPlate, !loot);
            Show(_playerMinus, !loot);
            Show(_npcCashPlate, !loot);
            Show(_npcMinus, !loot);
            Show(_lock, !loot);
            Show(_divider, !loot);
            Show(_balance, !loot);
            Show(_goods, !loot);
            Show(_cancel, !loot);
            Show(_confirm, !loot);
            Show(_lootPanel, loot);
            Show(_lootHeader, loot);
            Show(_lootHeading, loot);
            Show(_lootCount, loot);
            Show(_lootScrollbar, loot);
            Show(_lootScrollThumb, loot);
            Show(_takeAll, loot);
            Show(_takeAllText, loot);

            for (var i = 0; i < _yoursSlots.Length; i++) Show(_yoursSlots[i].Frame, !loot);
            for (var i = 0; i < _theirsSlots.Length; i++) Show(_theirsSlots[i].Frame, !loot);
            for (var i = 0; i < _lootSlots.Length; i++) Show(_lootSlots[i].Frame, loot);

            var mode = loot ? 1 : 0;
            if (loot)
            {
                Show(_barterBar, false);
                Show(_barterLabel, false);
            }

            HideHover();
            if (_layoutMode == mode) return;
            _layoutMode = mode;
            if (loot) LayoutLootGrid(_lootSlots);
            else
            {
                LayoutGrid(_yoursSlots, TradeMetrics(true));
                LayoutGrid(_theirsSlots, TradeMetrics(false));
            }
        }
    }
}
