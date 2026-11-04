// C5 widget binding: station picker, bills list, sub-mode selection and the 0.25 s bill poll.
// Kept apart from the presenter plumbing so each partial stays small and every widget stays null-safe.
using System;
using System.Collections.Generic;
using TMPro;
using UnityEngine;
using UnityEngine.UI;
using Zombera.Crafting;
using Zombera.Inventory.Crafting;

namespace Zombera.UI.SquadManagement
{
    public sealed partial class CraftingTabController
    {
        private void RefreshStationPicker(CraftingTabPresenter presenter)
        {
            if (stationPickerContent == null && stationPickerHintText == null)
            {
                return;
            }

            if (_selectedRecipe == null)
            {
                ClearChildren(stationPickerContent);
                if (stationPickerHintText) stationPickerHintText.text = string.Empty;
                return;
            }

            var picker = presenter.BuildStationPicker(_selectedRecipe.Id, PresenterPosition());
            if (picker.HandCraft)
            {
                ClearChildren(stationPickerContent);
                if (stationPickerHintText) stationPickerHintText.text = "Hand craft";
                return;
            }

            if (picker.Options.Count == 0)
            {
                ClearChildren(stationPickerContent);
                if (stationPickerHintText) stationPickerHintText.text = picker.Hint ?? string.Empty;
                return;
            }

            if (string.IsNullOrEmpty(_selectedStationId) || !HasStation(picker, _selectedStationId))
            {
                _selectedStationId = picker.SelectedStationId;
            }

            ClearChildren(stationPickerContent);
            if (stationPickerHintText) stationPickerHintText.text = string.Empty;
            if (stationOptionPrefab == null)
            {
                return;
            }

            for (var i = 0; i < picker.Options.Count; i++)
            {
                var optionState = picker.Options[i];
                var option = Instantiate(stationOptionPrefab, stationPickerContent);
                option.gameObject.SetActive(true);
                var optionRect = option.transform as RectTransform;
                if (optionRect != null)
                {
                    optionRect.anchorMin = new Vector2(0f, 1f);
                    optionRect.anchorMax = new Vector2(1f, 1f);
                    optionRect.pivot = new Vector2(0.5f, 1f);
                    optionRect.anchoredPosition = new Vector2(0f, -i * 36f);
                    optionRect.sizeDelta = new Vector2(0f, 34f);
                }

                var label = option.GetComponentInChildren<TMP_Text>(true);
                if (label)
                {
                    label.text = StationOptionText(optionState);
                }

                var captured = optionState;
                option.onClick.RemoveAllListeners();
                option.onClick.AddListener(() => SelectStation(captured.StationId));
                if (option.targetGraphic != null)
                {
                    option.targetGraphic.color = string.Equals(
                        optionState.StationId, _selectedStationId, StringComparison.Ordinal)
                        ? new Color(0.85f, 0.28f, 0.24f, 1f)
                        : new Color(0.82f, 0.82f, 0.82f, 1f);
                }
            }
        }

        private static bool HasStation(CraftingStationPickerState picker, string stationId)
        {
            for (var i = 0; i < picker.Options.Count; i++)
            {
                if (string.Equals(picker.Options[i].StationId, stationId, StringComparison.Ordinal))
                {
                    return true;
                }
            }

            return false;
        }

        private static string StationOptionText(CraftingStationOptionState option)
        {
            var text = option.TypeId + " " + RomanTier(option.Tier) +
                       "  " + option.DistanceMeters.ToString("0") + " m";
            return option.IsDefault ? text + " (nearest)" : text;
        }

        private static string RomanTier(int tier)
        {
            switch (tier)
            {
                case 1: return "I";
                case 2: return "II";
                case 3: return "III";
                default: return tier.ToString();
            }
        }

        private void SelectStation(string stationId)
        {
            _selectedStationId = stationId;
            RefreshPresenterWidgets();
        }

        private void RefreshBills(CraftingTabPresenter presenter)
        {
            if (billListContent == null && billEmptyText == null)
            {
                return;
            }

            var service = CraftingService.Instance;
            if (service == null || service.World == null)
            {
                return;
            }

            var count = service.World.Bills.CopyOpenBills(_billBuffer);
            var signature = BillSignature(count);
            if (signature == _lastBillSignature)
            {
                return;
            }

            _lastBillSignature = signature;
            presenter.BuildBillRows(_billRows);
            ClearChildren(billListContent);
            if (billEmptyText)
            {
                billEmptyText.gameObject.SetActive(_billRows.Count == 0);
            }

            if (billRowPrefab == null)
            {
                return;
            }

            for (var i = 0; i < _billRows.Count; i++)
            {
                var row = Instantiate(billRowPrefab, billListContent);
                row.gameObject.SetActive(true);
                var rowRect = row.transform as RectTransform;
                if (rowRect != null)
                {
                    rowRect.anchorMin = new Vector2(0f, 1f);
                    rowRect.anchorMax = new Vector2(1f, 1f);
                    rowRect.pivot = new Vector2(0.5f, 1f);
                    rowRect.anchoredPosition = new Vector2(0f, -i * 46f);
                    rowRect.sizeDelta = new Vector2(0f, 42f);
                }

                row.Bind(_billRows[i], CancelBill);
            }
        }

        private int BillSignature(int count)
        {
            var hash = 17;
            for (var i = 0; i < count; i++)
            {
                var bill = _billBuffer[i];
                hash = (hash * 31) + (bill.BillId != null ? StringComparer.Ordinal.GetHashCode(bill.BillId) : 0);
                hash = (hash * 31) + bill.Done;
                hash = (hash * 31) + bill.Count;
                hash = (hash * 31) + (int)bill.Mode;
                hash = (hash * 31) + Mathf.RoundToInt(bill.ProgressMinutes * 100f);
            }

            return hash;
        }

        private void CancelBill(string actionId)
        {
            var service = CraftingService.Instance;
            if (service == null || service.World == null || string.IsNullOrEmpty(actionId))
            {
                return;
            }

            var billId = actionId.StartsWith("cancel:", StringComparison.Ordinal)
                ? actionId.Substring("cancel:".Length)
                : actionId;
            List<TakenItem> refund;
            service.World.Bills.CancelBill(
                billId,
                "Cancelled from F3",
                service.StoresFor(_currentUnit, _currentInventory),
                out refund);
            _lastBillSignature = int.MinValue;
            RefreshPresenterWidgets();
        }
    }
}
