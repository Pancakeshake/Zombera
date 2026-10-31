// Pointer routing: your offer selects/removes, their stock marks wanted, cash +/- steps
// by 1 (shift = 10), the lock balances, and the baked CANCEL / CONFIRM buttons commit.
using UnityEngine;
using UnityEngine.EventSystems;
using Zombera.Economy;
using Zombera.Economy.Host;

namespace Zombera.World.Economy.UI
{
    public sealed partial class TradeWindow
    {
        private sealed class SlotClickRelay : MonoBehaviour, IPointerClickHandler
        {
            public TradeWindow Owner;
            public int Side;
            public int Index;

            public void OnPointerClick(PointerEventData eventData)
            {
                if (Owner == null) return;
                var right = eventData != null && eventData.button == PointerEventData.InputButton.Right;
                Owner.OnSlotClicked(Side, Index, right);
            }
        }

        private sealed class SlotHoverRelay : MonoBehaviour, IPointerEnterHandler, IPointerExitHandler
        {
            public TradeWindow Owner;
            public int Side;
            public int Index;

            public void OnPointerEnter(PointerEventData eventData)
            {
                if (Owner != null) Owner.OnSlotHover(Side, Index, true);
            }

            public void OnPointerExit(PointerEventData eventData)
            {
                if (Owner != null) Owner.OnSlotHover(Side, Index, false);
            }
        }

        private sealed class SlotScrollRelay : MonoBehaviour, IScrollHandler
        {
            public TradeWindow Owner;

            public void OnScroll(PointerEventData eventData)
            {
                if (Owner == null || eventData == null) return;
                Owner.OnStockScroll(eventData.scrollDelta.y > 0f ? -1 : 1);
            }
        }

        private void OnSlotClicked(int side, int index, bool right)
        {
            if (_session == null) return;
            if (_session.Mode == TradeSessionMode.Loot)
            {
                _selectedSide = 2;
                _selectedIndex = index;
                RefreshAll();
                return;
            }

            if (side == 0)
            {
                if (!TryGetEntry(0, index, out var own)) return;
                _selectedSide = 0;
                _selectedIndex = index;
                if (right) RemoveOne(0, own);
                RefreshAll();
                return;
            }

            var stockIndex = index + _stockOffset;
            if (!TryGetEntry(1, stockIndex, out var entry)) return;
            _selectedSide = 1;
            _selectedIndex = stockIndex;
            if (right) RemoveOne(1, entry);
            else _session.AddNpcLine(entry.DefId, 1, entry.Quality, entry.Stolen);
            RefreshAll();
        }

        private void OnStockScroll(int direction)
        {
            if (_session == null || _session.Mode == TradeSessionMode.Loot) return;
            _stockOffset = Mathf.Max(0, _stockOffset + direction * TradeWindowLayout.GridCols);
            RefreshAll();
        }

        private void RemoveOne(int side, StockEntry entry)
        {
            var index = FindLineIndex(side, entry.DefId, entry.Quality, entry.Stolen);
            if (index < 0) return;
            var lines = side == 0 ? _session.PlayerLines : _session.NpcLines;
            SetQuantity(side, index, lines[index].Quantity - 1);
        }

        private void SetQuantity(int side, int index, int quantity)
        {
            if (side == 0) _session.SetPlayerQuantity(index, quantity);
            else _session.SetNpcQuantity(index, quantity);
        }

        private void OnCashStep(int side, int direction)
        {
            if (_session == null || _session.Mode == TradeSessionMode.Loot) return;
            var step = ShiftHeld() ? 10 : 1;
            var quantity = Mathf.Max(0, CashQuantity(side) + direction * step);
            SetCash(side, quantity);
            RefreshAll();
        }

        private void SetCash(int side, int quantity)
        {
            var index = FindLineIndex(
                side,
                EconomyIds.CurrencyCash,
                EconomyIds.CurrencyCashQuality,
                0);
            if (index >= 0)
            {
                if (side == 0) _session.RemovePlayerLine(index);
                else _session.RemoveNpcLine(index);
            }

            if (quantity <= 0) return;
            if (side == 0) _session.AddPlayerCash(quantity);
            else _session.AddNpcCash(quantity);
        }

        private void OnBalance()
        {
            if (_session == null || _session.Mode == TradeSessionMode.Loot) return;
            var cash = _session.CashToBalance;
            SetCash(0, 0);
            SetCash(1, 0);
            if (cash > 0) SetCash(0, cash);
            else if (cash < 0) SetCash(1, -cash);
            RefreshAll();
        }

        private static bool ShiftHeld()
        {
#if ENABLE_INPUT_SYSTEM
            var keyboard = UnityEngine.InputSystem.Keyboard.current;
            return keyboard != null
                && (keyboard.leftShiftKey.isPressed || keyboard.rightShiftKey.isPressed);
#else
            return UnityEngine.Input.GetKey(KeyCode.LeftShift)
                || UnityEngine.Input.GetKey(KeyCode.RightShift);
#endif
        }

        private void OnAccept()
        {
            if (_session == null) return;
            var result = _session.Accept();
            if (result.Ok || _session == null) return;
            _goods.text = "Refused: " + result.Refusal;
        }

        private void OnTakeAll()
        {
            if (_session == null || _session.Mode != TradeSessionMode.Loot) return;
            _session.Accept();
        }

        private void OnCancel()
        {
            if (_session != null) _session.Close();
        }
    }
}
