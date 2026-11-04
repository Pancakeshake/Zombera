using System;
using TMPro;
using UnityEngine;
using UnityEngine.UI;
using Zombera.Characters;
using Zombera.Crafting;
using Zombera.Inventory;
using Zombera.Inventory.Crafting;
using Zombera.UI;

namespace Zombera.UI.SquadManagement
{
    public sealed partial class CraftingTabController : MonoBehaviour
    {
        [Header("Editor Scene Layout")]
        [SerializeField]
        [Tooltip("Populate category buttons, recipe rows, and ingredient rows in the Scene view for layout work.")]
        private bool populateEditorLayoutPreview = true;

        [SerializeField]
        [Tooltip("Before Play, copy preview row sizes into the source prefabs so runtime Instantiate matches Scene view edits.")]
        private bool autoApplyPreviewLayoutToPrefabsOnPlay = true;

        [Header("Captured Row Layout (drives runtime spawn sizes)")]
        [SerializeField] private CraftingRowLayoutCapture categoryRowLayout;
        [SerializeField] private CraftingRowLayoutCapture recipeRowLayout;
        [SerializeField] private CraftingRowLayoutCapture ingredientRowLayout;

        [SerializeField] [Min(1)]
        private int editorPreviewRecipesPerCategory = 2;

        [SerializeField] [Min(1)]
        private int editorPreviewIngredientCount = 4;

        [SerializeField] private string editorPreviewSelectedRecipeName = "Wooden Spear";
        [SerializeField] private string editorPreviewSelectedCategory = "Weapons";
        [TextArea(2, 4)]
        [SerializeField]
        private string editorPreviewDescription = "A simple sharpened wooden pole for close combat.";
        [SerializeField] private string editorPreviewSkillRequirement = "Required: Engineering 2";
        [SerializeField] private string editorPreviewStationRequirement = "Station: Workbench";
        [SerializeField] [Min(1)]
        private int editorPreviewQuantity = 1;

        [SerializeField] private string[] editorPreviewIngredientNames =
        {
            "Wood Plank", "Rope", "Scrap Metal", "Cloth Rag"
        };

        [SerializeField] private int[] editorPreviewIngredientOwned = { 6, 2, 1, 4 };
        [SerializeField] private int[] editorPreviewIngredientRequired = { 4, 2, 3, 1 };

        [Header("Filters")]
        [SerializeField] private TMP_InputField searchBar;
        [SerializeField] private Transform categoryButtonContainer;
        [SerializeField] private Button categoryButtonPrefab;

        [Header("Recipe List")]
        [SerializeField] private RectTransform recipeListContent;
        [SerializeField] private CraftingRecipeListItem recipeListItemPrefab;

        [Header("Recipe Details")]
        [SerializeField] private Image detailIcon;
        [SerializeField] private TMP_Text detailName;
        [SerializeField] private TMP_Text detailCategory;
        [SerializeField] private TMP_Text detailDescription;
        [SerializeField] private TMP_Text detailSkillReq;
        [SerializeField] private TMP_Text detailStationReq;
        [SerializeField] private RectTransform ingredientListContent;
        [SerializeField] private IngredientListItem ingredientListItemPrefab;

        [Header("Quantity Controls")]
        [SerializeField] private TMP_Text quantityText;
        [SerializeField] private Button minusButton;
        [SerializeField] private Button plusButton;
        [SerializeField] private Button maxButton;

        [Header("Actions")]
        [SerializeField] private Button craftButton;
        [SerializeField] private Button queueButton;

        [Header("Context")]
        [SerializeField] private TMP_Text contextText;

        private RecipeDef _selectedRecipe;
        private int _craftQuantity = 1;
        private CraftCategory? _selectedCategory;
        private IUnit _currentUnit;
        private IInventoryHolder _currentInventory;

        private void Awake()
        {
            if (!Application.isPlaying) return;

            ClearRuntimePreviewArtifacts();
            if (searchBar) searchBar.onValueChanged.AddListener(_ => RefreshRecipeList());
            if (minusButton) minusButton.onClick.AddListener(() => AdjustQuantity(-1));
            if (plusButton) plusButton.onClick.AddListener(() => AdjustQuantity(1));
            if (maxButton) maxButton.onClick.AddListener(SetMaxQuantity);
            if (craftButton) craftButton.onClick.AddListener(CraftNow);
            if (queueButton) queueButton.onClick.AddListener(QueueCraft);

            InitializeCategoryButtons();
            InitializeCraftingWidgets();
        }

        private void ClearRuntimePreviewArtifacts()
        {
            UILayoutPreviewUtility.ClearPreviewChildren(categoryButtonContainer);
            UILayoutPreviewUtility.ClearPreviewChildren(recipeListContent);
            UILayoutPreviewUtility.ClearPreviewChildren(ingredientListContent);
        }

        private void InitializeCategoryButtons()
        {
            if (categoryButtonContainer == null || categoryButtonPrefab == null) return;

            UILayoutPreviewUtility.ClearAllChildren(categoryButtonContainer);

            var allBtn = Instantiate(categoryButtonPrefab, categoryButtonContainer);
            ApplyCapturedRowLayout(allBtn.transform as RectTransform, categoryRowLayout);
            allBtn.GetComponentInChildren<TMP_Text>().text = "ALL";
            allBtn.onClick.AddListener(() => SelectCategoryByKind(null));

            // CraftCategory (not the retired CraftingCategory) so Medical gets its own row without a
            // prefab change; the editor preview still enumerates the legacy enum.
            foreach (CraftCategory cat in Enum.GetValues(typeof(CraftCategory)))
            {
                var btn = Instantiate(categoryButtonPrefab, categoryButtonContainer);
                ApplyCapturedRowLayout(btn.transform as RectTransform, categoryRowLayout);
                btn.GetComponentInChildren<TMP_Text>().text = cat.ToString().ToUpperInvariant();
                btn.onClick.AddListener(() => SelectCategoryByKind(cat));
            }

            if (categoryRowLayout.hasCapture && categoryButtonContainer is RectTransform categoryRect)
                LayoutRebuilder.ForceRebuildLayoutImmediate(categoryRect);
        }

        private static void ApplyCapturedRowLayout(RectTransform row, CraftingRowLayoutCapture capture)
        {
            capture.ApplySizeTo(row);
        }

        public void Build(RectTransform host, TMP_FontAsset font, Sprite panelBackground, Sprite slotBackground)
        {
            // Placeholder implementation to satisfy the original signature if needed.
            // In the prefab-based workflow, we rely on the prefab setup.
        }

        public void SetContextSurvivor(string displayName)
        {
            if (contextText == null) return;
            contextText.text = "Operator: " + (string.IsNullOrWhiteSpace(displayName) ? "-" : displayName);
        }

        public void SetContext(IUnit unit, IInventoryHolder inventory)
        {
            if (_currentInventory != null)
            {
                _currentInventory.OnInventoryChanged -= UpdateDetailsDisplay;
            }

            _currentUnit = unit;
            _currentInventory = inventory;
            _presenter = null;

            if (_currentInventory != null)
            {
                _currentInventory.OnInventoryChanged += UpdateDetailsDisplay;
            }

            RefreshRecipeList();
        }

        private void OnDestroy()
        {
            if (_currentInventory != null)
            {
                _currentInventory.OnInventoryChanged -= UpdateDetailsDisplay;
            }
        }

        /// <summary>Kept for scene/prefab callers; Medical has no legacy enum value and is not mapped.</summary>
        public void SelectCategory(CraftingCategory? category)
        {
            SelectCategoryByKind(ToCraftCategory(category));
        }

        private void SelectCategoryByKind(CraftCategory? category)
        {
            _selectedCategory = category;
            RefreshRecipeList();
        }

        public void RefreshRecipeList()
        {
            if (!Application.isPlaying) return;
            if (recipeListContent == null || recipeListItemPrefab == null) return;

            ClearChildren(recipeListContent);
            var service = CraftingService.Instance;
            if (service == null)
            {
                ClearDetails();
                return;
            }

            var rows = PresenterRecipeRows();
            RecipeDef firstVisible = null;
            for (var i = 0; i < rows.Count; i++)
            {
                var row = rows[i];
                if (!TryGetPresenterRecipe(row.RecipeId, out var recipe)) continue;
                if (row.Known && !PassesFilter(recipe)) continue;

                var item = Instantiate(recipeListItemPrefab, recipeListContent);
                ApplyCapturedRowLayout(item.transform as RectTransform, recipeRowLayout);
                if (row.Known)
                {
                    item.Setup(recipe, () => SelectRecipe(recipe));
                    if (firstVisible == null) firstVisible = recipe;
                }
                else
                {
                    item.SetupLocked(recipe, row.LockedHint);
                }
            }

            if (_selectedRecipe != null &&
                (!service.IsKnown(_selectedRecipe.Id) || !PassesFilter(_selectedRecipe)))
            {
                _selectedRecipe = null;
            }

            if (_selectedRecipe == null && firstVisible != null)
            {
                SelectRecipe(firstVisible);
                return;
            }

            if (_selectedRecipe == null)
            {
                ClearDetails();
            }
            else
            {
                UpdateDetailsDisplay();
            }
        }

        private bool PassesFilter(RecipeDef recipe)
        {
            if (recipe == null) return false;
            if (_selectedCategory.HasValue && recipe.Category != _selectedCategory.Value) return false;
            return searchBar == null || string.IsNullOrWhiteSpace(searchBar.text) ||
                   recipe.DisplayName.IndexOf(searchBar.text, StringComparison.OrdinalIgnoreCase) >= 0;
        }

        private void SelectRecipe(RecipeDef recipe)
        {
            _selectedRecipe = recipe;
            _craftQuantity = 1;
            UpdateDetailsDisplay();
        }

        private void ClearDetails()
        {
            _selectedRecipe = null;
            UpdateDetailsDisplay();
        }

        private void UpdateDetailsDisplay()
        {
            if (_selectedRecipe == null)
            {
                if (detailName) detailName.text = "Select a recipe";
                if (detailIcon) detailIcon.enabled = false;
                if (detailCategory) detailCategory.text = string.Empty;
                if (detailDescription) detailDescription.text = string.Empty;
                if (detailSkillReq) detailSkillReq.text = string.Empty;
                if (detailStationReq) detailStationReq.text = string.Empty;
                UpdateIngredientList();
                UpdateQuantityDisplay();
                UpdateCraftButtonState();
                RefreshPresenterWidgets();
                return;
            }

            UpdateDetailIcon(_selectedRecipe);
            if (detailName) detailName.text = _selectedRecipe.DisplayName;
            if (detailCategory) detailCategory.text = _selectedRecipe.Category.ToString();
            if (detailDescription) detailDescription.text = ResolveDescription(_selectedRecipe);
            if (detailSkillReq) detailSkillReq.text =
                $"Required: {SkillDisplayName(_selectedRecipe.SkillKey)} {_selectedRecipe.MinLevel}";
            if (detailStationReq) detailStationReq.text = StationLine(_selectedRecipe);

            UpdateIngredientList();
            UpdateQuantityDisplay();
            UpdateCraftButtonState();
            RefreshPresenterWidgets();
        }

        private void UpdateDetailIcon(RecipeDef recipe)
        {
            if (detailIcon == null) return;
            var sprite = ResolveIcon(recipe);
            detailIcon.enabled = sprite != null;
            detailIcon.sprite = sprite;
        }

        /// <summary>Small key -> display map; unknown keys show the key verbatim.</summary>
        private static string SkillDisplayName(string skillKey)
        {
            switch (skillKey)
            {
                case "crafting": return "Crafting";
                case "cooking": return "Cooking";
                case "mechanics": return "Mechanics";
                case "medical": return "Medical";
                case "engineering": return "Engineering";
                case "vigilance": return "Vigilance";
                case "scavenging": return "Scavenging";
                default: return string.IsNullOrEmpty(skillKey) ? "Crafting" : skillKey;
            }
        }

        /// <summary>C4: "needs &lt;type&gt;" while no station of that type/tier is in reach; the detail text otherwise.</summary>
        private string StationLine(RecipeDef recipe)
        {
            var service = CraftingService.Instance;
            var hint = service != null ? service.StationHint(recipe, _currentUnit, _currentInventory) : null;
            return hint ?? StationText(recipe);
        }

        private static string StationText(RecipeDef recipe)
        {
            var station = recipe.Station;
            if (string.IsNullOrEmpty(station.TypeId) ||
                string.Equals(station.TypeId, StationTypes.None, StringComparison.Ordinal))
            {
                return "Station: None";
            }

            return $"Station: {station.TypeId} (tier {station.MinTier})";
        }

        private void UpdateIngredientList()
        {
            if (ingredientListContent == null || ingredientListItemPrefab == null) return;

            ClearChildren(ingredientListContent);
            if (_selectedRecipe == null) return;

            var stores = StoresForSelected();
            var inputs = _selectedRecipe.Inputs;
            for (var i = 0; i < inputs.Count; i++)
            {
                var item = Instantiate(ingredientListItemPrefab, ingredientListContent);
                ApplyCapturedRowLayout(item.transform as RectTransform, ingredientRowLayout);
                item.Setup(inputs[i], stores);
            }
        }

        private void AdjustQuantity(int delta)
        {
            if (_selectedRecipe == null) return;
            _craftQuantity = Mathf.Clamp(
                _craftQuantity + delta, 1, CraftingService.MaxBillQuantity);
            UpdateQuantityDisplay();
            UpdateCraftButtonState();
        }

        private void SetMaxQuantity()
        {
            if (_selectedRecipe == null) return;
            _craftQuantity = CalculateMaxAffordable(_selectedRecipe);
            UpdateQuantityDisplay();
            UpdateCraftButtonState();
        }

        private int CalculateMaxAffordable(RecipeDef recipe)
        {
            var stores = StoresForSelected();
            if (recipe == null || stores == null) return 1;

            var max = CraftingService.MaxBillQuantity;
            var inputs = recipe.Inputs;
            for (var i = 0; i < inputs.Count; i++)
            {
                var line = inputs[i];
                var owned = line.UsesTag ? stores.CountTag(line.Tag) : stores.Count(line.DefId);
                if (line.Qty > 0)
                {
                    max = Mathf.Min(max, owned / line.Qty);
                }
            }

            return Mathf.Clamp(max, 1, CraftingService.MaxBillQuantity);
        }

        private void UpdateQuantityDisplay()
        {
            if (quantityText) quantityText.text = _craftQuantity.ToString();
        }

        private void UpdateCraftButtonState()
        {
            var service = CraftingService.Instance;
            var canCraft = _subMode == CraftingSubMode.Craft &&
                           _selectedRecipe != null &&
                           service != null &&
                           service.CanCraftNow(_selectedRecipe, _currentUnit, _currentInventory);
            var canAct = canCraft || CanExecuteSubMode(service);

            if (craftButton) craftButton.interactable = canAct;
            if (queueButton) queueButton.interactable = canCraft;
        }

        // Craft/Repair post a bill; Salvage executes immediately on the chosen bag item.
        private void CraftNow()
        {
            switch (_subMode)
            {
                case CraftingSubMode.Repair:
                    QueueRepairSelected();
                    return;
                case CraftingSubMode.Salvage:
                    SalvageSelected();
                    return;
                default:
                    PostBill();
                    return;
            }
        }

        private void QueueCraft()
        {
            PostBill();
        }

        private void PostBill()
        {
            if (_selectedRecipe == null) return;
            var service = CraftingService.Instance;
            if (service == null) return;

            if (service.QueueCraft(
                    _selectedRecipe, _currentUnit, _currentInventory, _craftQuantity, _selectedStationId) != null)
            {
                _lastBillSignature = int.MinValue;
                UpdateDetailsDisplay();
            }
        }

        private ICraftStores StoresForSelected()
        {
            var service = CraftingService.Instance;
            return service != null ? service.StoresFor(_currentUnit, _currentInventory) : null;
        }

        private static Sprite ResolveIcon(RecipeDef recipe)
        {
            var outputs = recipe.Outputs;
            if (outputs == null || outputs.Count == 0) return null;
            return InventoryRuntime.TryGetDefinition(outputs[0].DefId, out var def) ? def.inventoryIcon : null;
        }

        private static string ResolveDescription(RecipeDef recipe)
        {
            var outputs = recipe.Outputs;
            if (outputs == null || outputs.Count == 0) return string.Empty;
            return InventoryRuntime.TryGetDefinition(outputs[0].DefId, out var def) ? def.description : string.Empty;
        }

        private static CraftCategory? ToCraftCategory(CraftingCategory? category)
        {
            if (!category.HasValue) return null;
            switch (category.Value)
            {
                case CraftingCategory.Tools: return CraftCategory.Tools;
                case CraftingCategory.Weapons: return CraftCategory.Weapons;
                case CraftingCategory.Supplies: return CraftCategory.Supplies;
                case CraftingCategory.Food: return CraftCategory.Food;
                case CraftingCategory.Ammo: return CraftCategory.Ammo;
                default: return CraftCategory.Misc;
            }
        }

        private static void ClearChildren(Transform root)
        {
            if (root == null) return;
            foreach (Transform child in root)
            {
                if (Application.isPlaying) Destroy(child.gameObject);
                else DestroyImmediate(child.gameObject);
            }
        }
    }
}
