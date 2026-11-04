// C5 presenter binding for the F3 tab. All new serialized fields live here so CraftingTabController.cs
// stays under the line limit; every widget is optional, and a prefab without them keeps working.
using System;
using System.Collections.Generic;
using TMPro;
using UnityEngine;
using UnityEngine.UI;
using Zombera.Characters;
using Zombera.Crafting;
using Zombera.Inventory;
using Zombera.Inventory.Crafting;

namespace Zombera.UI.SquadManagement
{
    public sealed partial class CraftingTabController
    {
        [Header("C5 Crafting Presenter")]
        [SerializeField] private Button craftModeButton;
        [SerializeField] private Button salvageModeButton;
        [SerializeField] private Button repairModeButton;
        [SerializeField] private Image subModeIcon;
        [SerializeField] private TMP_Text subModeStatusText;
        [SerializeField] private TMP_Text detailWorkText;
        [SerializeField] private TMP_Text qualityPreviewText;
        [SerializeField] private RectTransform stationPickerContent;
        [SerializeField] private Button stationOptionPrefab;
        [SerializeField] private TMP_Text stationPickerHintText;
        [SerializeField] private RectTransform billListContent;
        [SerializeField] private CraftingBillRow billRowPrefab;
        [SerializeField] private TMP_Text billEmptyText;
        [SerializeField] private Image billRepeatIcon;

        private readonly List<CraftingRecipeRowState> _recipeRows = new List<CraftingRecipeRowState>(32);
        private readonly List<CraftingBillRowState> _billRows = new List<CraftingBillRowState>(8);
        private readonly List<CraftBill> _billBuffer = new List<CraftBill>(8);
        private readonly List<CraftingSalvageRowState> _salvageRows = new List<CraftingSalvageRowState>(16);
        private readonly System.Text.StringBuilder _qualityBuilder = new System.Text.StringBuilder(96);

        private CraftingTabPresenter _presenter;
        private CraftingWorld _presenterWorld;
        private IUnit _presenterUnit;
        private IInventoryHolder _presenterInventory;
        private CraftingSubMode _subMode;
        private string _selectedStationId;
        private string _selectedSalvageDefId;
        private float _nextBillRefresh;
        private int _lastBillSignature = int.MinValue;
        private bool _widgetsWired;
        private bool _loggedMissingWidgets;

        private void InitializeCraftingWidgets()
        {
            if (_widgetsWired)
            {
                return;
            }

            _widgetsWired = true;
            if (!HasAnyPresenterWidget())
            {
                LogMissingPresenterWidgetsOnce();
                return;
            }

            if (craftModeButton) craftModeButton.onClick.AddListener(() => SetSubMode(CraftingSubMode.Craft));
            if (salvageModeButton) salvageModeButton.onClick.AddListener(() => SetSubMode(CraftingSubMode.Salvage));
            if (repairModeButton) repairModeButton.onClick.AddListener(() => SetSubMode(CraftingSubMode.Repair));
            SetSubMode(CraftingSubMode.Craft);
        }

        private bool HasAnyPresenterWidget()
        {
            return craftModeButton != null || salvageModeButton != null || repairModeButton != null ||
                   subModeStatusText != null || detailWorkText != null || qualityPreviewText != null ||
                   stationPickerContent != null || stationPickerHintText != null ||
                   billListContent != null || billRowPrefab != null || billEmptyText != null;
        }

        private void LogMissingPresenterWidgetsOnce()
        {
            if (_loggedMissingWidgets)
            {
                return;
            }

            _loggedMissingWidgets = true;
            Debug.Log(
                "[CraftingTab] C5 presenter widgets are absent from this prefab; " +
                "station picker, quality preview, bills and sub-modes stay hidden. Run CraftingTabPrefabPatch.");
        }

        private void SetSubMode(CraftingSubMode mode)
        {
            _subMode = mode;
            _selectedStationId = null;
            _selectedSalvageDefId = null;
            if (mode == CraftingSubMode.Salvage ||
                (mode == CraftingSubMode.Craft && _selectedRecipe != null && _selectedRecipe.IsRepair) ||
                (mode == CraftingSubMode.Repair && _selectedRecipe != null && !_selectedRecipe.IsRepair))
            {
                _selectedRecipe = null;
            }

            RefreshRecipeList();
            RefreshPresenterWidgets();
        }

        private CraftingTabPresenter EnsurePresenter()
        {
            var service = CraftingService.Instance;
            if (service == null || service.World == null)
            {
                _presenter = null;
                _presenterWorld = null;
                return null;
            }

            if (_presenter != null &&
                ReferenceEquals(_presenterWorld, service.World) &&
                ReferenceEquals(_presenterUnit, _currentUnit) &&
                ReferenceEquals(_presenterInventory, _currentInventory))
            {
                return _presenter;
            }

            _presenterWorld = service.World;
            _presenterUnit = _currentUnit;
            _presenterInventory = _currentInventory;
            _presenter = new CraftingTabPresenter(
                service.Catalog,
                service.World.Recipes,
                service.Stations,
                service.StoresFor(_currentUnit, _currentInventory),
                service.ToolsFor(_currentUnit, _currentInventory),
                key => service.SkillLevelFor(_currentUnit, key),
                HasItemDefinition,
                service.World.Bills,
                service.Salvage,
                service.Random);
            return _presenter;
        }

        private static bool HasItemDefinition(string defId)
        {
            return InventoryRuntime.TryGetDefinition(defId, out _);
        }

        /// <summary>Rows for the current sub-mode. Salvage has no recipe rows; its list is text.</summary>
        private List<CraftingRecipeRowState> PresenterRecipeRows()
        {
            var presenter = EnsurePresenter();
            if (presenter == null)
            {
                _recipeRows.Clear();
                return _recipeRows;
            }

            if (_subMode == CraftingSubMode.Repair)
            {
                presenter.BuildRepairRows(_recipeRows);
                return _recipeRows;
            }

            if (_subMode == CraftingSubMode.Salvage)
            {
                _recipeRows.Clear();
                return _recipeRows;
            }

            presenter.BuildRecipeRows(
                _selectedCategory,
                searchBar != null ? searchBar.text : null,
                _recipeRows);
            return _recipeRows;
        }

        private bool TryGetPresenterRecipe(string recipeId, out RecipeDef recipe)
        {
            var presenter = EnsurePresenter();
            if (presenter != null)
            {
                return presenter.TryGetRecipe(recipeId, out recipe);
            }

            recipe = null;
            return false;
        }

        private void RefreshPresenterWidgets()
        {
            var presenter = EnsurePresenter();
            if (presenter == null)
            {
                ClearPresenterWidgets();
                return;
            }

            UpdateSubModeStatus(presenter);
            RefreshStationPicker(presenter);
            UpdatePresenterDetail(presenter);
            RefreshBills(presenter);
            RefreshModeButtonVisuals();
        }

        private void UpdatePresenterDetail(CraftingTabPresenter presenter)
        {
            if (_selectedRecipe == null)
            {
                if (detailWorkText) detailWorkText.text = string.Empty;
                if (qualityPreviewText) qualityPreviewText.text = string.Empty;
                return;
            }

            var detail = presenter.BuildDetail(_selectedRecipe.Id);
            if (detailWorkText)
            {
                detailWorkText.text = detail.Found
                    ? "Work: " + detail.WorkMinutes.ToString("0.#") + " min / " +
                      detail.SkillName + " " + detail.SkillLevel.ToString("0")
                    : string.Empty;
            }

            var stationTier = SelectedStationTier(detail);
            var toolTier = HighestToolTier(detail);
            var preview = presenter.BuildQualityPreview(_selectedRecipe.Id, stationTier, toolTier);
            UpdateQualityPreview(preview);
        }

        private int SelectedStationTier(CraftingRecipeDetailState detail)
        {
            if (string.IsNullOrEmpty(_selectedStationId) || _presenter == null)
            {
                return detail.StationMinTier < 1 ? 1 : detail.StationMinTier;
            }

            RecipeDef recipe;
            if (!_presenter.TryGetRecipe(detail.RecipeId, out recipe))
            {
                return 1;
            }

            var picker = _presenter.BuildStationPicker(detail.RecipeId, PresenterPosition());
            for (var i = 0; i < picker.Options.Count; i++)
            {
                if (string.Equals(picker.Options[i].StationId, _selectedStationId, StringComparison.Ordinal))
                {
                    return picker.Options[i].Tier;
                }
            }

            return 1;
        }

        private static int HighestToolTier(CraftingRecipeDetailState detail)
        {
            if (detail.Tools == null)
            {
                return 0;
            }

            var highest = 0;
            for (var i = 0; i < detail.Tools.Count; i++)
            {
                if (detail.Tools[i].HeldTier > highest)
                {
                    highest = detail.Tools[i].HeldTier;
                }
            }

            return highest;
        }

        private void UpdateQualityPreview(CraftingQualityPreviewState preview)
        {
            if (qualityPreviewText == null)
            {
                return;
            }

            if (!preview.HasPreview || preview.Probabilities == null || preview.Probabilities.Length < 5)
            {
                qualityPreviewText.text = "Quality: fixed (Common)";
                return;
            }

            _qualityBuilder.Length = 0;
            _qualityBuilder.Append("Quality: ");
            for (var tier = 0; tier < 5; tier++)
            {
                if (tier > 0)
                {
                    _qualityBuilder.Append("  ");
                }

                _qualityBuilder.Append(QualityEffects.TierName(tier));
                _qualityBuilder.Append(' ');
                _qualityBuilder.Append(Mathf.RoundToInt(preview.Probabilities[tier] * 100f));
                _qualityBuilder.Append('%');
            }

            qualityPreviewText.text = _qualityBuilder.ToString();
        }

        private void UpdateSubModeStatus(CraftingTabPresenter presenter)
        {
            if (subModeStatusText == null)
            {
                return;
            }

            var state = presenter.BuildSubMode(_subMode);
            if (_subMode == CraftingSubMode.Salvage)
            {
                subModeStatusText.text = SalvageStatus(presenter);
                return;
            }

            if (_subMode == CraftingSubMode.Repair)
            {
                subModeStatusText.text = RepairStatus(presenter);
                return;
            }

            subModeStatusText.text = state.ActionEnabled ? string.Empty : (state.DisabledReason ?? string.Empty);
        }

        private string SalvageStatus(CraftingTabPresenter presenter)
        {
            var defId = _selectedSalvageDefId;
            if (string.IsNullOrEmpty(defId))
            {
                presenter.BuildSalvageRows(_salvageRows);
                defId = _salvageRows.Count > 0 ? _salvageRows[0].DefId : null;
            }

            if (string.IsNullOrEmpty(defId))
            {
                return "Salvage: no salvage table entries. " +
                       CraftingTabPresenter.SubModeReason(CraftingSubMode.Salvage);
            }

            var detail = presenter.BuildSalvageDetail(defId, 1f);
            if (!detail.Found)
            {
                return "Salvage " + defId + ": no table entry. " +
                       CraftingTabPresenter.SubModeReason(CraftingSubMode.Salvage);
            }

            _qualityBuilder.Length = 0;
            _qualityBuilder.Append("Salvage ").Append(defId).Append(": ");
            for (var i = 0; i < detail.Lines.Count; i++)
            {
                if (i > 0)
                {
                    _qualityBuilder.Append(", ");
                }

                _qualityBuilder.Append(detail.Lines[i].DefId).Append(" x").Append(detail.Lines[i].Qty);
            }

            _qualityBuilder.Append(". ").Append(detail.DisabledReason);
            return _qualityBuilder.ToString();
        }

        private string RepairStatus(CraftingTabPresenter presenter)
        {
            var recipeId = _selectedRecipe != null ? _selectedRecipe.Id : null;
            if (string.IsNullOrEmpty(recipeId))
            {
                presenter.BuildRepairRows(_recipeRows);
                recipeId = _recipeRows.Count > 0 ? _recipeRows[0].RecipeId : null;
            }

            if (string.IsNullOrEmpty(recipeId))
            {
                return "Repair: no repair recipes. " +
                       CraftingTabPresenter.SubModeReason(CraftingSubMode.Repair);
            }

            var detail = presenter.BuildRepairDetail(recipeId, 0.4f, 0.8f);
            if (!detail.Found)
            {
                return "Repair: select a repair recipe. " + detail.DisabledReason;
            }

            _qualityBuilder.Length = 0;
            _qualityBuilder.Append("Repair ").Append(detail.DisplayName)
                .Append(": condition ").Append(detail.ConditionBefore.ToString("0.00"))
                .Append(" -> ").Append(detail.ConditionAfter.ToString("0.00"))
                .Append(", max ").Append(detail.MaxConditionAfter.ToString("0.00"))
                .Append(". ").Append(detail.DisabledReason);
            return _qualityBuilder.ToString();
        }

        private void RefreshModeButtonVisuals()
        {
            if (subModeIcon)
            {
                var sprite = subModeIcon.sprite;
                switch (_subMode)
                {
                    case CraftingSubMode.Salvage:
                        CraftingTabIconLookup.Apply(subModeIcon, "IconBtn_Salvage", sprite);
                        break;
                    case CraftingSubMode.Repair:
                        CraftingTabIconLookup.Apply(subModeIcon, "IconBtn_Repair", sprite);
                        break;
                    default:
                        CraftingTabIconLookup.Apply(subModeIcon, "IconBtn_Book", sprite);
                        break;
                }
            }

            if (billRepeatIcon)
            {
                CraftingTabIconLookup.Apply(billRepeatIcon, "IconBtn_BillRepeat", billRepeatIcon.sprite);
            }
        }

        private void ClearPresenterWidgets()
        {
            if (detailWorkText) detailWorkText.text = string.Empty;
            if (qualityPreviewText) qualityPreviewText.text = string.Empty;
            if (subModeStatusText) subModeStatusText.text = string.Empty;
            if (stationPickerHintText) stationPickerHintText.text = string.Empty;
            if (billEmptyText) billEmptyText.gameObject.SetActive(false);
            ClearChildren(stationPickerContent);
            ClearChildren(billListContent);
            _lastBillSignature = int.MinValue;
        }

        private void Update()
        {
            if (!Application.isPlaying || !isActiveAndEnabled || !_widgetsWired ||
                Time.unscaledTime < _nextBillRefresh)
            {
                return;
            }

            _nextBillRefresh = Time.unscaledTime + 0.25f;
            var presenter = EnsurePresenter();
            if (presenter != null)
            {
                RefreshBills(presenter);
            }
        }

        private System.Numerics.Vector3 PresenterPosition()
        {
            if (_currentUnit is Component unitComponent)
            {
                var position = unitComponent.transform.position;
                return new System.Numerics.Vector3(position.x, position.y, position.z);
            }

            if (_currentInventory is Component inventoryComponent)
            {
                var position = inventoryComponent.transform.position;
                return new System.Numerics.Vector3(position.x, position.y, position.z);
            }

            return System.Numerics.Vector3.Zero;
        }
    }
}
