// GodotSquadJobsModels.cs — Milestone G45. Autonomous camp-job types, Kenshi learn-by-doing
// XP curve, and unlockable perks. Pure static math + value types: headless-safe, self-contained
// so it never collides with ZomberaMain.cs / SmokeTests.cs / ParityHooks.cs.
using System.Collections.Generic;

namespace Zombera.GodotSpike
{
    // RimWorld/Kenshi-style autonomous camp jobs (7). Priority 0..4 per member: 0=Disabled, 1=Highest.
    public enum SquadJobType { GuardGate, HaulLoot, FarmCrops, ChopWood, CraftAmmo, HealWounded, RefuelGenerator }

    // Tier-1 UnitStatCatalog skill axes (Lv 1..100). Named to mirror the live catalogue.
    public enum SquadSkill { Melee, Firearms, Athletics, Medical, Farming, Mechanics, Stealth, Scavenging, Crafting, Leadership }

    public enum SquadPerk { Parkour, FieldMedic, MasterMechanic, Deadeye, Ghost, IronStomach, PackMule }

    public static class SquadJobsCatalog
    {
        public const int MaxLevel = 100;
        public const int PerkUnlockLevel = 20;

        // Skill trained by doing each job (learn-by-doing).
        public static readonly IReadOnlyDictionary<SquadJobType, SquadSkill> JobSkill = new Dictionary<SquadJobType, SquadSkill>
        {
            { SquadJobType.GuardGate, SquadSkill.Firearms },
            { SquadJobType.HaulLoot, SquadSkill.Scavenging },
            { SquadJobType.FarmCrops, SquadSkill.Farming },
            { SquadJobType.ChopWood, SquadSkill.Athletics },
            { SquadJobType.CraftAmmo, SquadSkill.Crafting },
            { SquadJobType.HealWounded, SquadSkill.Medical },
            { SquadJobType.RefuelGenerator, SquadSkill.Mechanics },
        };

        // Skill that, on reaching PerkUnlockLevel, grants each perk.
        public static readonly IReadOnlyDictionary<SquadSkill, SquadPerk> PerkSkill = new Dictionary<SquadSkill, SquadPerk>
        {
            { SquadSkill.Athletics, SquadPerk.Parkour },
            { SquadSkill.Medical, SquadPerk.FieldMedic },
            { SquadSkill.Mechanics, SquadPerk.MasterMechanic },
            { SquadSkill.Firearms, SquadPerk.Deadeye },
            { SquadSkill.Stealth, SquadPerk.Ghost },
            { SquadSkill.Farming, SquadPerk.IronStomach },
            { SquadSkill.Scavenging, SquadPerk.PackMule },
        };

        // Work (effort units) a single job cycle costs before it completes.
        public static float JobWorkCost(SquadJobType job) => job switch
        {
            SquadJobType.HealWounded => 3f,
            SquadJobType.RefuelGenerator => 2f,
            SquadJobType.CraftAmmo => 4f,
            _ => 2.5f,
        };

        // Cumulative XP needed to be AT level L (xpToNext(k)=50k => cumulative 25*(L-1)*L).
        public static float CumulativeXpForLevel(int level) => 25f * (level - 1) * level;

        public static int LevelForXp(float xp)
        {
            int lvl = 1;
            while (lvl < MaxLevel && CumulativeXpForLevel(lvl + 1) <= xp) lvl++;
            return lvl;
        }

        // Live skill multiplier: 0.5x at Lv1 ramping to 2.0x at Lv100.
        public static float SkillMultiplier(int level) => 0.5f + 1.5f * (level - 1) / (MaxLevel - 1);

        // Returns the perk unlocked by crossing PerkUnlockLevel in skill, or null.
        public static SquadPerk? PerkFor(SquadSkill skill, int newLevel, int oldLevel)
        {
            if (oldLevel >= PerkUnlockLevel || newLevel < PerkUnlockLevel) return null;
            return PerkSkill.TryGetValue(skill, out var perk) ? perk : (SquadPerk?)null;
        }
    }
}
