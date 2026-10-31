// Item hover card: sheet slot + bar plate, with name, base value, quality, condition and
// the stolen/fence line. Built once and repositioned next to the hovered slot.
using TMPro;
using UnityEngine;
using UnityEngine.UI;
using Zombera.Economy;
using Zombera.Inventory;

namespace Zombera.World.Economy.UI
{
    public sealed partial class TradeWindow
    {
        private void BuildHoverCard()
        {
            _hoverCard = MakeImage("HoverCard", _root, "Trade_Bar_Plate_Long", PanelColor);
            _hoverCard.raycastTarget = false;
            Place(_hoverCard.rectTransform, 8f, 8f, TradeWindowLayout.HoverW, TradeWindowLayout.HoverH);

            _hoverIcon = MakeImage("HoverIcon", _hoverCard.transform, "Trade_ItemSlot", SlotColor);
            PlaceChild(_hoverIcon.rectTransform, 8f, 8f, 74f, 74f);

            _hoverName = MakeText("HoverName", _hoverCard.transform, string.Empty, 15f,
                TextAlignmentOptions.Left, TextColor, true);
            PlaceChild(_hoverName.rectTransform, 92f, 10f, 178f, 22f);

            _hoverDetail = MakeText("HoverDetail", _hoverCard.transform, string.Empty, 11f,
                TextAlignmentOptions.TopLeft, DimTextColor, false);
            _hoverDetail.textWrappingMode = TextWrappingModes.Normal;
            _hoverDetail.overflowMode = TextOverflowModes.Overflow;
            PlaceChild(_hoverDetail.rectTransform, 92f, 32f, 178f, 78f);

            _hoverCard.gameObject.SetActive(false);
        }

        private void OnSlotHover(int side, int index, bool entering)
        {
            if (!entering)
            {
                HideHover();
                return;
            }

            if (_session == null)
            {
                HideHover();
                return;
            }

            var visibleIndex = index;
            var lookupIndex = side == 1 ? index + _stockOffset : index;
            if (!TryGetEntry(side, lookupIndex, out var entry))
            {
                HideHover();
                return;
            }

            ShowHover(side, visibleIndex, entry);
        }

        private void ShowHover(int side, int visibleIndex, StockEntry entry)
        {
            _hoverName.text = DisplayName(entry.DefId);
            _hoverDetail.text = BuildHoverDetail(side, entry);
            PositionHover(side, visibleIndex);
            _hoverCard.gameObject.SetActive(true);
            _hoverCard.transform.SetAsLastSibling();
        }

        private void HideHover()
        {
            if (_hoverCard != null) _hoverCard.gameObject.SetActive(false);
        }

        private string BuildHoverDetail(int side, StockEntry entry)
        {
            var text = "Base $" + _session.UnitValue(entry.DefId, entry.Quality)
                .ToString("0.00", System.Globalization.CultureInfo.InvariantCulture)
                + " \u00b7 quality " + QualityName(entry.Quality);
            if (TryCondition(side, entry, out var percent))
            {
                text += "\nCondition " + percent + "%";
            }

            if (entry.Stolen != 0)
            {
                text += "\nStolen from #" + entry.Stolen
                    + " \u2014 fences pay 60%";
            }

            return text;
        }

        private bool TryCondition(int side, StockEntry entry, out int percent)
        {
            percent = 0;
            IItemStore store = side == 0 ? _session.PlayerStore : _session.NpcStore;
            if (store == null) return false;

            var contents = store.Contents;
            for (var i = 0; i < contents.Count; i++)
            {
                var item = contents[i];
                if (item == null || item.MaxCondition <= 0f) continue;
                if (!string.Equals(item.DefId, entry.DefId, System.StringComparison.Ordinal)) continue;
                if ((byte)item.Quality != entry.Quality) continue;
                if (item.StolenFromOwnerKey != entry.Stolen) continue;
                percent = Mathf.Clamp(
                    Mathf.RoundToInt(item.Condition / item.MaxCondition * 100f), 0, 100);
                return true;
            }

            return false;
        }

        private void PositionHover(int side, int visibleIndex)
        {
            var slot = side == 0 ? _yoursSlots[visibleIndex]
                : side == 1 ? _theirsSlots[visibleIndex]
                : _lootSlots[visibleIndex];
            var slotX = slot.Frame.anchoredPosition.x;
            var slotY = -slot.Frame.anchoredPosition.y;
            var x = slotX + slot.Frame.sizeDelta.x + TradeWindowLayout.HoverGap;
            if (x + TradeWindowLayout.HoverW > TradeWindowLayout.DesignWidth - 8f)
            {
                x = slotX - TradeWindowLayout.HoverW - TradeWindowLayout.HoverGap;
            }

            var y = slotY;
            if (y + TradeWindowLayout.HoverH > TradeWindowLayout.DesignHeight - 8f)
            {
                y = TradeWindowLayout.DesignHeight - TradeWindowLayout.HoverH - 8f;
            }

            Place(_hoverCard.rectTransform, Mathf.Max(8f, x), Mathf.Max(8f, y),
                TradeWindowLayout.HoverW, TradeWindowLayout.HoverH);
        }
    }
}
