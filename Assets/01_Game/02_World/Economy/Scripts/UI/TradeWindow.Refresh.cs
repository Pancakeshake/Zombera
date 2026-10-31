// Refreshes from TradeSession.Changed only: offer/stock grids, head totals, cash rows,
// status strip, baked-button state and the barter-only bar. Loot reuses the stock grid.
using System.Collections.Generic;
using System.Globalization;
using UnityEngine;
using Zombera.Economy;
using Zombera.Economy.Host;
using Zombera.Inventory;

namespace Zombera.World.Economy.UI
{
    public sealed partial class TradeWindow
    {
        private struct StockEntry
        {
            public string DefId;
            public int Quantity;
            public byte Quality;
            public long Stolen;
        }

        private const int StockCapacity = 64;
        private readonly List<StockEntry> _yours = new List<StockEntry>(TradeWindowLayout.GridSlots);
        private readonly List<StockEntry> _theirs = new List<StockEntry>(StockCapacity);
        private readonly List<StockEntry> _loot = new List<StockEntry>(StockCapacity);
        private int _stockOffset;

        private void RefreshAll()
        {
            if (_session == null) return;
            var loot = _session.Mode == TradeSessionMode.Loot;
            ApplyModeLayout(loot);
            if (loot) RefreshLoot();
            else RefreshTrade();
            _title.text = loot ? "LOOT" : "TRADE";
        }

        private void RefreshTrade()
        {
            CopyPlayerLines();
            RefreshStock(_session.Wallet, _theirs, StockCapacity);
            ClampStockOffset();
            RefreshOfferSlots();
            RefreshStockSlots();
            RefreshTotals();
            RefreshCashRows();
            RefreshStatus();
            RefreshConfirm();
            RefreshBarter();
        }

        private void RefreshLoot()
        {
            RefreshStock(_session.NpcStore, _loot, StockCapacity);
            RefreshLootSlots();
            _lootCount.text = _loot.Count.ToString(CultureInfo.InvariantCulture)
                + (_loot.Count == 1 ? " stack" : " stacks");
            var hasGoods = _session.HasNpcGoods;
            _takeAll.interactable = hasGoods;
            _takeAllText.color = hasGoods ? TextColor : DimTextColor;
            _takeAllImage.color = Tinted(_takeAllImage, ButtonColor, hasGoods);
        }

        private void CopyPlayerLines()
        {
            _yours.Clear();
            var lines = _session.PlayerLines;
            for (var i = 0; i < lines.Count; i++)
            {
                var line = lines[i];
                if (IsCash(line.DefId)) continue;
                Merge(_yours, line.DefId, line.Quantity, line.Quality, line.StolenFromOwnerKey,
                    TradeWindowLayout.GridSlots);
            }
        }

        private static void RefreshStock(IItemStore store, List<StockEntry> into, int capacity)
        {
            into.Clear();
            if (store == null) return;

            var contents = store.Contents;
            for (var i = 0; i < contents.Count; i++)
            {
                var item = contents[i];
                if (item == null || item.Quantity <= 0 || string.IsNullOrEmpty(item.DefId)) continue;
                if (IsCash(item.DefId)) continue;
                Merge(into, item.DefId, item.Quantity, (byte)item.Quality,
                    item.StolenFromOwnerKey, capacity);
            }
        }

        private static void Merge(
            List<StockEntry> into,
            string defId,
            int quantity,
            byte quality,
            long stolen,
            int capacity)
        {
            for (var i = 0; i < into.Count; i++)
            {
                var existing = into[i];
                if (!string.Equals(existing.DefId, defId, System.StringComparison.Ordinal)
                    || existing.Quality != quality
                    || existing.Stolen != stolen)
                {
                    continue;
                }

                existing.Quantity += quantity;
                into[i] = existing;
                return;
            }

            if (into.Count >= capacity) return;
            into.Add(new StockEntry { DefId = defId, Quantity = quantity, Quality = quality, Stolen = stolen });
        }

        private void ClampStockOffset()
        {
            var max = Mathf.Max(0, _theirs.Count - _theirsSlots.Length);
            _stockOffset = Mathf.Clamp(_stockOffset, 0, max);
        }

        private void RefreshOfferSlots()
        {
            for (var i = 0; i < _yoursSlots.Length; i++)
            {
                if (i >= _yours.Count)
                {
                    HideChildren(_yoursSlots[i]);
                    continue;
                }

                var entry = _yours[i];
                var selected = _selectedSide == 0 && _selectedIndex == i;
                var price = "$" + _session.SellPrice(entry.DefId, entry.Stolen != 0)
                    .ToString(CultureInfo.InvariantCulture);
                ShowSlot(_yoursSlots[i], entry, price, entry.Quantity, selected, false, true);
            }
        }

        private void RefreshStockSlots()
        {
            var selectedIndex = _selectedSide == 1 ? _selectedIndex - _stockOffset : -1;
            for (var i = 0; i < _theirsSlots.Length; i++)
            {
                var index = i + _stockOffset;
                if (index >= _theirs.Count)
                {
                    HideChildren(_theirsSlots[i]);
                    continue;
                }

                var entry = _theirs[index];
                var wanted = WantedQuantity(entry);
                var price = "$" + _session.BuyPrice(entry.DefId, entry.Quality)
                    .ToString(CultureInfo.InvariantCulture);
                ShowSlot(_theirsSlots[i], entry, price, wanted > 0 ? wanted : entry.Quantity,
                    selectedIndex == i, wanted > 0, true);
            }

            RefreshScrollThumb();
        }

        private void RefreshLootSlots()
        {
            var selected = _selectedSide == 2 ? _selectedIndex : -1;
            for (var i = 0; i < _lootSlots.Length; i++)
            {
                if (i >= _loot.Count)
                {
                    HideChildren(_lootSlots[i]);
                    continue;
                }

                ShowSlot(_lootSlots[i], _loot[i], string.Empty, _loot[i].Quantity,
                    selected == i, false, false);
            }
        }

        private void ShowSlot(
            SlotView slot,
            StockEntry entry,
            string price,
            int badgeQty,
            bool selected,
            bool wanted,
            bool showPrice)
        {
            Show(slot.Name, true);
            slot.Name.text = ShortName(entry.DefId);
            Show(slot.Qty, true);
            slot.Qty.text = "x" + badgeQty.ToString(CultureInfo.InvariantCulture);
            Show(slot.PriceChip, showPrice);
            Show(slot.Price, showPrice);
            if (showPrice) slot.Price.text = price;
            var hot = entry.Stolen != 0;
            Show(slot.HotChip, hot);
            Show(slot.Hot, hot);
            var selection = wanted ? 1 : selected ? (showPrice ? 2 : 1) : 0;
            SetSelection(slot, selection);
        }

        private void SetSelection(SlotView slot, int mode)
        {
            Show(slot.Selection, mode != 0);
            if (mode == 1)
            {
                SetImage(slot.Selection, "Trade_ItemSlot_Frame_Red",
                    new Color(0.70f, 0.20f, 0.16f, 0.35f));
            }
            else if (mode == 2)
            {
                SetImage(slot.Selection, "Trade_ItemSlot_Frame_Silver",
                    new Color(0.80f, 0.85f, 0.90f, 0.25f));
            }
        }

        private int WantedQuantity(StockEntry entry)
        {
            var lines = _session.NpcLines;
            for (var i = 0; i < lines.Count; i++)
            {
                var line = lines[i];
                if (IsCash(line.DefId)) continue;
                if (string.Equals(line.DefId, entry.DefId, System.StringComparison.Ordinal)
                    && line.Quality == entry.Quality
                    && line.StolenFromOwnerKey == entry.Stolen)
                {
                    return line.Quantity;
                }
            }

            return 0;
        }

        private void RefreshTotals()
        {
            _yoursTotal.text = "$" + Mathf.RoundToInt((float)_session.ValueToNpc)
                .ToString(CultureInfo.InvariantCulture);
            _theirsTotal.text = "$" + Mathf.CeilToInt((float)_session.ValueFromNpc)
                .ToString(CultureInfo.InvariantCulture);
        }

        private void RefreshCashRows()
        {
            _playerCashAmount.text = CashQuantity(0).ToString(CultureInfo.InvariantCulture);
            _npcCashAmount.text = CashQuantity(1).ToString(CultureInfo.InvariantCulture);
        }

        private void RefreshStatus()
        {
            var cash = _session.CashToBalance;
            if (cash > 0) _balance.text = "You pay $" + cash.ToString(CultureInfo.InvariantCulture);
            else if (cash < 0) _balance.text = "They pay you $" + (-cash).ToString(CultureInfo.InvariantCulture);
            else _balance.text = "Even trade";

            _goods.text = "Your goods " + Vu(_session.ValueToNpc) + " vu \u00b7 Their goods "
                + Vu(_session.ValueFromNpc) + " vu";
        }

        private void RefreshConfirm()
        {
            var acceptable = _session.IsAcceptable;
            _confirm.interactable = acceptable;
            _confirmImage.color = Tinted(_confirmImage, ButtonColor, acceptable);
        }

        private void RefreshBarter()
        {
            var barter = _session.CashWorth < EconomyTuning.Default.CashAcceptThreshold;
            Show(_barterBar, barter);
            Show(_barterLabel, barter);
            _playerCashPlate.color = Tinted(_playerCashPlate, PanelColor, !barter);
            _npcCashPlate.color = Tinted(_npcCashPlate, PanelColor, !barter);
            _playerCashAmount.color = barter ? DimTextColor : TextColor;
            _npcCashAmount.color = barter ? DimTextColor : TextColor;
            _playerMinus.interactable = !barter;
            _playerCashAdd.interactable = !barter;
            _npcMinus.interactable = !barter;
            _npcCashAdd.interactable = !barter;
            _lock.interactable = !barter;
        }

        private void RefreshScrollThumb()
        {
            var max = Mathf.Max(1, _theirs.Count - _theirsSlots.Length);
            var travel = TradeWindowLayout.ScrollbarH - TradeWindowLayout.ScrollThumbH;
            var y = TradeWindowLayout.ScrollThumbY + travel * (_stockOffset / (float)max);
            Place(_scrollThumb.rectTransform, TradeWindowLayout.ScrollThumbX, y,
                TradeWindowLayout.ScrollThumbW, TradeWindowLayout.ScrollThumbH);
        }

        private int CashQuantity(int side)
        {
            var lines = side == 0 ? _session.PlayerLines : _session.NpcLines;
            for (var i = 0; i < lines.Count; i++)
            {
                if (IsCash(lines[i].DefId)) return lines[i].Quantity;
            }

            return 0;
        }

        private bool TryGetEntry(int side, int index, out StockEntry entry)
        {
            entry = default;
            var list = side == 0 ? _yours : side == 1 ? _theirs : _loot;
            if (index < 0 || index >= list.Count) return false;
            entry = list[index];
            return true;
        }

        private int FindLineIndex(int side, string defId, byte quality, long stolen)
        {
            var lines = side == 0 ? _session.PlayerLines : _session.NpcLines;
            for (var i = 0; i < lines.Count; i++)
            {
                var line = lines[i];
                if (string.Equals(line.DefId, defId, System.StringComparison.Ordinal)
                    && line.Quality == quality
                    && line.StolenFromOwnerKey == stolen)
                {
                    return i;
                }
            }

            return -1;
        }

        private static bool IsCash(string defId)
        {
            return string.Equals(defId, EconomyIds.CurrencyCash, System.StringComparison.Ordinal);
        }

        private static string Vu(double value)
        {
            return value.ToString("0.0", CultureInfo.InvariantCulture);
        }

        private static string ShortName(string defId)
        {
            var name = DisplayName(defId);
            if (name.Length <= 12) return name;
            return name.Substring(0, 11) + "\u2026";
        }

        private static string DisplayName(string defId)
        {
            if (string.IsNullOrEmpty(defId)) return string.Empty;
            var catalog = InventoryRuntime.Catalog;
            if (catalog != null && catalog.TryGet(defId, out var def) && !string.IsNullOrEmpty(def.DisplayName))
            {
                return def.DisplayName;
            }

            return defId;
        }

        private static string QualityName(byte quality)
        {
            switch (quality)
            {
                case 0: return "Poor";
                case 1: return "Common";
                case 2: return "Good";
                case 3: return "Excellent";
                default: return "Masterwork";
            }
        }
    }
}
