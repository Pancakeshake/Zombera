// C5: plain view state for the F3 crafting tab (PLAN.md §14). No engine types: the UI adapter maps
// these structs onto TMP/Image widgets and the presenter fills caller-owned lists to avoid per-frame garbage.
using System.Collections.Generic;

namespace Zombera.Crafting
{
    /// <summary>The tab's three sub-modes; Salvage/Repair execution lands in C6.</summary>
    public enum CraftingSubMode
    {
        Craft,
        Salvage,
        Repair
    }

    /// <summary>One recipe row: known rows offer an action, locked rows carry their discovery hint.</summary>
    public struct CraftingRecipeRowState
    {
        public string RecipeId;
        public string DisplayName;
        public CraftCategory Category;
        public bool Known;
        public string LockedHint;
        public string OutputDefId;
        public bool IsRepair;
    }

    public struct CraftingInputLineState
    {
        public string DefId;
        public string Tag;
        public bool UsesTag;
        public int Owned;
        public int Needed;
        public bool Satisfied;
    }

    public struct CraftingToolLineState
    {
        public string Tag;
        public int MinTier;
        public int HeldTier;
        public bool Satisfied;
    }

    /// <summary>Detail panel state for one recipe, all values already resolved for the selected unit.</summary>
    public struct CraftingRecipeDetailState
    {
        public bool Found;
        public string RecipeId;
        public string DisplayName;
        public CraftCategory Category;
        public string SkillKey;
        public string SkillName;
        public float SkillLevel;
        public int MinLevel;
        public bool MeetsLevel;
        public float WorkMinutes;
        public float BaseWorkMinutes;
        public string StationTypeId;
        public int StationMinTier;
        public bool IsRepair;
        public List<CraftingInputLineState> Inputs;
        public List<CraftingToolLineState> Tools;
    }

    public struct CraftingStationOptionState
    {
        public string StationId;
        public string TypeId;
        public int Tier;
        public float DistanceMeters;
        public bool IsDefault;
    }

    /// <summary>Station picker: eligible stations within the 40 m default, nearest first.</summary>
    public struct CraftingStationPickerState
    {
        public bool HandCraft;
        public string RequiredTypeId;
        public int RequiredMinTier;
        public string SelectedStationId;
        public int SelectedIndex;
        public string Hint;
        public List<CraftingStationOptionState> Options;
    }

    /// <summary>Five expected-tier probabilities in Poor..Masterwork order; empty when no preview.</summary>
    public struct CraftingQualityPreviewState
    {
        public bool HasPreview;
        public float[] Probabilities;
    }

    public struct CraftingBillRowState
    {
        public string BillId;
        public string RecipeName;
        public CraftBillMode Mode;
        public string ModeText;
        public int Done;
        public int Count;
        public float Progress01;
        public string StationLabel;
        public string CancelActionId;
    }

    public struct CraftingSalvageRowState
    {
        public string DefId;
    }

    public struct CraftingSalvageLineState
    {
        public string DefId;
        public int Qty;
    }

    public struct CraftingSalvageDetailState
    {
        public bool Found;
        public string DefId;
        public float Condition;
        public List<CraftingSalvageLineState> Lines;
        public int TotalQuantity;
        public bool ActionEnabled;
        public string DisabledReason;
    }

    public struct CraftingRepairDetailState
    {
        public bool Found;
        public string RecipeId;
        public string DisplayName;
        public float ConditionBefore;
        public float MaxConditionBefore;
        public float ConditionAfter;
        public float MaxConditionAfter;
        public bool ActionEnabled;
        public string DisabledReason;
    }

    /// <summary>Sub-mode availability: Craft is live; Salvage/Repair are disabled with the C6 reason.</summary>
    public struct CraftingSubModeState
    {
        public CraftingSubMode Mode;
        public bool ActionEnabled;
        public string DisabledReason;
    }
}
