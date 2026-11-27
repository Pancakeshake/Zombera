// Pure recipe model (PLAN.md §4). No engine types: positions and randomness live behind seams.
using System.Collections.Generic;

namespace Zombera.Crafting
{
    public enum CraftCategory
    {
        Tools,
        Weapons,
        Supplies,
        Food,
        Ammo,
        Misc,
        Medical
    }

    public enum QualityMode
    {
        None,
        Rolled,
        InheritLowest,
        RollCappedByLowest
    }

    public enum DiscoveryKind
    {
        Starter,
        Book,
        Teach,
        Experiment,
        Level
    }

    /// <summary>One consumed input line: exactly one of <see cref="DefId"/> / <see cref="Tag"/>.</summary>
    public struct IngredientLine
    {
        public string DefId;
        public string Tag;
        public int Qty;

        public bool UsesTag
        {
            get { return string.IsNullOrEmpty(DefId) && !string.IsNullOrEmpty(Tag); }
        }

        public static IngredientLine FromDef(string defId, int qty)
        {
            return new IngredientLine { DefId = defId, Tag = null, Qty = qty };
        }

        public static IngredientLine FromTag(string tag, int qty)
        {
            return new IngredientLine { DefId = null, Tag = tag, Qty = qty };
        }
    }

    /// <summary>A required (non-consumed) tool line.</summary>
    public struct ToolLine
    {
        public string Tag;
        public int MinTier;

        public static ToolLine Create(string tag, int minTier)
        {
            return new ToolLine { Tag = tag, MinTier = minTier };
        }
    }

    /// <summary>Station requirement; <c>TypeId == "none"</c> means hand craft.</summary>
    public struct StationReq
    {
        public string TypeId;
        public int MinTier;

        public static StationReq Hand
        {
            get { return new StationReq { TypeId = StationTypes.None, MinTier = 1 }; }
        }

        public static StationReq At(string typeId, int minTier)
        {
            return new StationReq { TypeId = typeId, MinTier = minTier };
        }
    }

    /// <summary>One produced output line; quality is written per produced instance.</summary>
    public struct OutputLine
    {
        public string DefId;
        public int Qty;

        public static OutputLine Create(string defId, int qty)
        {
            return new OutputLine { DefId = defId, Qty = qty };
        }
    }

    /// <summary>How a recipe becomes known. <see cref="Arg"/> carries book id / npc role.</summary>
    public struct DiscoveryArg
    {
        public DiscoveryKind Kind;
        public string Arg;

        public static DiscoveryArg Starter
        {
            get { return new DiscoveryArg { Kind = DiscoveryKind.Starter, Arg = "" }; }
        }

        public static DiscoveryArg Book(string bookId)
        {
            return new DiscoveryArg { Kind = DiscoveryKind.Book, Arg = bookId };
        }

        public static DiscoveryArg Teach(string npcRole)
        {
            return new DiscoveryArg { Kind = DiscoveryKind.Teach, Arg = npcRole };
        }

        public static DiscoveryArg Experiment
        {
            get { return new DiscoveryArg { Kind = DiscoveryKind.Experiment, Arg = "" }; }
        }

        public static DiscoveryArg Level
        {
            get { return new DiscoveryArg { Kind = DiscoveryKind.Level, Arg = "" }; }
        }
    }

    /// <summary>
    /// One recipe row. Repair recipes are marked by <see cref="RepairOf"/> (tag list, "a|b"),
    /// are Misc category, and may legitimately have no outputs.
    /// </summary>
    public sealed class RecipeDef
    {
        public string Id = "";
        public string DisplayName = "";
        public CraftCategory Category = CraftCategory.Misc;
        // Optional in JSON; absent rows keep the old Crafting-only behaviour.
        public string SkillKey = CraftBoardHandler.CraftingSkillKey;
        public List<IngredientLine> Inputs = new List<IngredientLine>();
        public List<ToolLine> Tools = new List<ToolLine>();
        public StationReq Station = StationReq.Hand;
        public float WorkMinutes;
        public int MinLevel;
        public List<OutputLine> Outputs = new List<OutputLine>();
        public QualityMode QualityMode = QualityMode.None;
        public float XpBase;
        // Catalog-resolved per-skill XP pacing multiplier, read from the top-level xpPacing block.
        public float XpPacing = 1f;
        // Catalog-resolved switch from the top-level trivialFalloff block. Direct construction keeps
        // the historical cut on; the shipped recipes.json turns it off until recipes pass minLevel 25.
        public bool TrivialFalloffEnabled = true;
        public DiscoveryArg Discovery = DiscoveryArg.Starter;
        public List<string> RepairOf = new List<string>();
        public float NoiseRadius;

        public bool IsRepair
        {
            get { return RepairOf != null && RepairOf.Count > 0; }
        }

        /// <summary>Board job type: cooking stations post "cook", everything else "craft".</summary>
        public string JobType
        {
            get { return StationTypes.IsCookStation(Station.TypeId) ? "cook" : "craft"; }
        }

        public float EffectiveWorkMinutes
        {
            get { return WorkMinutes < 0.001f ? 0.001f : WorkMinutes; }
        }
    }
}
