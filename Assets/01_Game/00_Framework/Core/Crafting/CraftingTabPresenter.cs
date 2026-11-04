// C5: pure presenter behind the F3 crafting tab (PLAN.md §6, §10, §11, §14). It owns no engine types
// and never touches the live stores: every value is resolved through the injected seams so the same
// state can be asserted offline.
using System;
using System.Collections.Generic;
using System.Numerics;
using Zombera.Core;

namespace Zombera.Crafting
{
    public sealed partial class CraftingTabPresenter
    {
        /// <summary>Default station reach; the nearest eligible station inside it is preselected.</summary>
        public const float DefaultSearchRadiusMeters = 40f;

        public const int QualityTierCount = 5;
        public const int StationOptionLimit = StationPicker.DefaultBufferSize;
        public const int SalvageLineLimit = 16;

        private const float QualityJitter = 0.12f;
        private const float QualityJitterSpan = QualityJitter * 2f;

        private readonly RecipeCatalog _catalog;
        private readonly RecipeBook _book;
        private readonly StationRegistry _stations;
        private readonly ICraftStores _stores;
        private readonly IToolProvider _tools;
        private readonly Func<string, float> _levelOf;
        private readonly Func<string, bool> _outputExists;
        private readonly CraftBillBook _bills;
        private readonly SalvageTable _salvage;
        private readonly IRandomSource _previewRandom;
        private readonly Func<string, int> _salvageCap;

        private readonly StationInfo[] _stationBuffer = new StationInfo[StationOptionLimit];
        private readonly List<CraftBill> _billBuffer = new List<CraftBill>(8);
        private readonly List<string> _salvageKeyBuffer = new List<string>(32);
        private readonly SalvageYield[] _salvageYieldBuffer = new SalvageYield[SalvageLineLimit];

        public CraftingTabPresenter(
            RecipeCatalog catalog,
            RecipeBook book,
            StationRegistry stations,
            ICraftStores stores,
            IToolProvider tools,
            Func<string, float> levelOf,
            Func<string, bool> outputExists,
            CraftBillBook bills,
            SalvageTable salvage = null,
            IRandomSource previewRandom = null,
            Func<string, int> salvageCap = null)
        {
            _catalog = catalog;
            _book = book;
            _stations = stations;
            _stores = stores;
            _tools = tools;
            _levelOf = levelOf ?? (_ => 0f);
            _outputExists = outputExists;
            _bills = bills;
            _salvage = salvage;
            _previewRandom = previewRandom;
            _salvageCap = salvageCap;
        }

        public float LevelOf(string skillKey)
        {
            return _levelOf(skillKey);
        }

        public bool TryGetRecipe(string recipeId, out RecipeDef recipe)
        {
            recipe = null;
            return _catalog != null && _catalog.TryGet(recipeId, out recipe);
        }

        /// <summary>Known and locked rows for one category bucket. Repair rows surface only in Repair mode.</summary>
        public void BuildRecipeRows(
            CraftCategory? category,
            string search,
            List<CraftingRecipeRowState> into)
        {
            into.Clear();
            if (_catalog == null)
            {
                return;
            }

            for (var i = 0; i < _catalog.All.Count; i++)
            {
                var recipe = _catalog.All[i];
                if (recipe == null || recipe.IsRepair || !PassesFilter(recipe, category, search))
                {
                    continue;
                }

                if (!CraftOutputGuard.HasAllOutputs(recipe, _outputExists))
                {
                    continue;
                }

                into.Add(RowFor(recipe, false));
            }
        }

        public List<CraftingRecipeRowState> BuildRecipeRows(CraftCategory? category, string search)
        {
            var rows = new List<CraftingRecipeRowState>();
            BuildRecipeRows(category, search, rows);
            return rows;
        }

        public CraftingRecipeDetailState BuildDetail(string recipeId)
        {
            var detail = new CraftingRecipeDetailState
            {
                Inputs = new List<CraftingInputLineState>(),
                Tools = new List<CraftingToolLineState>()
            };

            RecipeDef recipe;
            if (!TryGetRecipe(recipeId, out recipe))
            {
                return detail;
            }

            detail.Found = true;
            detail.RecipeId = recipe.Id;
            detail.DisplayName = recipe.DisplayName;
            detail.Category = recipe.Category;
            detail.SkillKey = recipe.SkillKey;
            detail.SkillName = SkillName(recipe.SkillKey);
            detail.SkillLevel = LevelOf(recipe.SkillKey);
            detail.MinLevel = recipe.MinLevel;
            detail.MeetsLevel = detail.SkillLevel >= recipe.MinLevel;
            detail.BaseWorkMinutes = recipe.EffectiveWorkMinutes;
            detail.WorkMinutes = WorkMinutesAt(recipe, detail.SkillLevel);
            detail.StationTypeId = recipe.Station.TypeId;
            detail.StationMinTier = recipe.Station.MinTier;
            detail.IsRepair = recipe.IsRepair;

            BuildInputs(recipe, detail.Inputs);
            BuildTools(recipe, detail.Tools);
            return detail;
        }

        private CraftingRecipeRowState RowFor(RecipeDef recipe, bool repair)
        {
            var known = _book != null && _book.IsKnown(recipe.Id);
            return new CraftingRecipeRowState
            {
                RecipeId = recipe.Id,
                DisplayName = recipe.DisplayName,
                Category = recipe.Category,
                Known = known,
                LockedHint = known ? null : LockedHintFor(recipe),
                OutputDefId = FirstOutput(recipe),
                IsRepair = repair
            };
        }

        private string LockedHintFor(RecipeDef recipe)
        {
            var hint = _book != null ? _book.LockedHint(recipe) : null;
            if (!string.IsNullOrEmpty(hint))
            {
                return hint;
            }

            return recipe.Discovery.Kind == DiscoveryKind.Starter ? "Starter" : "Locked";
        }

        private void BuildInputs(RecipeDef recipe, List<CraftingInputLineState> into)
        {
            var inputs = recipe.Inputs;
            if (inputs == null)
            {
                return;
            }

            for (var i = 0; i < inputs.Count; i++)
            {
                var line = inputs[i];
                var owned = OwnedFor(line);
                into.Add(new CraftingInputLineState
                {
                    DefId = line.DefId,
                    Tag = line.Tag,
                    UsesTag = line.UsesTag,
                    Owned = owned,
                    Needed = line.Qty,
                    Satisfied = owned >= line.Qty
                });
            }
        }

        private void BuildTools(RecipeDef recipe, List<CraftingToolLineState> into)
        {
            var tools = recipe.Tools;
            if (tools == null)
            {
                return;
            }

            for (var i = 0; i < tools.Count; i++)
            {
                var line = tools[i];
                var held = _tools == null ? -1 : _tools.HighestToolTier(line.Tag);
                into.Add(new CraftingToolLineState
                {
                    Tag = line.Tag,
                    MinTier = line.MinTier,
                    HeldTier = held,
                    Satisfied = held >= line.MinTier
                });
            }
        }

        private int OwnedFor(IngredientLine line)
        {
            if (_stores == null)
            {
                return 0;
            }

            return line.UsesTag ? _stores.CountTag(line.Tag) : _stores.Count(line.DefId);
        }

        private static string FirstOutput(RecipeDef recipe)
        {
            return recipe.Outputs != null && recipe.Outputs.Count > 0
                ? recipe.Outputs[0].DefId
                : null;
        }

        private static float WorkMinutesAt(RecipeDef recipe, float level)
        {
            var speed = CraftRules.HandCraftSpeed(level);
            return speed <= 0f ? recipe.EffectiveWorkMinutes : recipe.EffectiveWorkMinutes / speed;
        }

        private static bool PassesFilter(RecipeDef recipe, CraftCategory? category, string search)
        {
            if (category.HasValue && recipe.Category != category.Value)
            {
                return false;
            }

            if (string.IsNullOrWhiteSpace(search))
            {
                return true;
            }

            return recipe.DisplayName != null &&
                   recipe.DisplayName.IndexOf(search, StringComparison.OrdinalIgnoreCase) >= 0;
        }
    }
}
