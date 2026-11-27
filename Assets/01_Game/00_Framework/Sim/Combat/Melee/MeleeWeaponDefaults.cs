// Melee P1 pure data: one row per existing melee weapon. No engine dependency.
// Styles are CombatAttackStyle ints (persisted, append-only: SwordHeavyA=14 .. ImprovisedHeavy=19);
// they are ints here only so this file stays linkable by the pure offline test assembly.
namespace Zombera.Combat.Melee
{
    /// <summary>How the weapon is held; PLAN §1 (Melee1H / Melee2H).</summary>
    public enum MeleeHoldStyle
    {
        Melee1H = 0,
        Melee2H = 1
    }

    /// <summary>
    ///     One melee weapon's class data. Values come from PLAN §1/§4/§5.1; the class row is the P0
    ///     <see cref="MeleeClassProfiles" /> unless a field overrides it.
    /// </summary>
    public readonly struct MeleeWeaponDefault
    {
        /// <summary>LIVE ItemDefinition.itemId.</summary>
        public readonly string ItemId;

        /// <summary>LIVE-relative path of the ItemDefinition asset.</summary>
        public readonly string ItemPath;

        /// <summary>LIVE-relative path of the WeaponData asset that carries this melee data in P4.</summary>
        public readonly string WeaponDataPath;

        public readonly MeleeClass Class;
        public readonly bool TwoHanded;

        /// <summary>Soft Strength requirement (PLAN §4): Katana 10, Fire_Axe 15, Pool_cue 10, Sledge 40.</summary>
        public readonly int RequiredStrength;

        /// <summary>Swing weight kg. INFERRED for every row (no authored weight exists in LIVE).</summary>
        public readonly float WeightKg;

        /// <summary>Reach in metres; class default unless overridden.</summary>
        public readonly float ReachMeters;

        /// <summary>CombatAttackStyle int for the light swing (append-only enum).</summary>
        public readonly int LightStyle;

        /// <summary>CombatAttackStyle int for the heavy swing (append-only enum).</summary>
        public readonly int HeavyStyle;

        public readonly TakedownKind Takedown;
        public readonly MeleeHoldStyle HoldStyle;

        /// <summary>ItemDefinition.WeaponSlot int: Hand_R=0, Hand_L=1, Back=2, Hip_R=3, Hip_L=4, Chest=5.</summary>
        public readonly int SheathSlot;/// <summary>True for every row in P1: no authored swing weight exists, so the value is inferred.</summary>
        public readonly bool WeightInferred;

        public MeleeWeaponDefault(string itemId, string itemPath, string weaponDataPath, MeleeClass meleeClass,
            bool twoHanded, int requiredStrength, float weightKg, float reachMeters, int lightStyle, int heavyStyle,
            TakedownKind takedown, MeleeHoldStyle holdStyle, int sheathSlot)
        {
            ItemId = itemId;
            ItemPath = itemPath;
            WeaponDataPath = weaponDataPath;
            Class = meleeClass;
            TwoHanded = twoHanded;
            RequiredStrength = requiredStrength;
            WeightKg = weightKg;
            ReachMeters = reachMeters;
            LightStyle = lightStyle;
            HeavyStyle = heavyStyle;
            Takedown = takedown;
            HoldStyle = holdStyle;
            SheathSlot = sheathSlot;
            WeightInferred = true;
        }
    }

    /// <summary>PLAN §1/§4/§5.1 rows for the five melee weapons that exist in LIVE.</summary>
    public static class MeleeWeaponDefaults
    {
        /// <summary>CombatAttackStyle.SwordSlash = 8.</summary>
        public const int SwordSlashStyle = 8;

        /// <summary>CombatAttackStyle.SwordHeavyA = 14 (appended in P1).</summary>
        public const int SwordHeavyAStyle = 14;

        /// <summary>CombatAttackStyle.BluntLight = 16 (appended in P1).</summary>
        public const int BluntLightStyle = 16;

        /// <summary>CombatAttackStyle.BluntHeavy = 17 (appended in P1).</summary>
        public const int BluntHeavyStyle = 17;

        /// <summary>CombatAttackStyle.ImprovisedLight = 18 (appended in P1).</summary>
        public const int ImprovisedLightStyle = 18;

        /// <summary>CombatAttackStyle.ImprovisedHeavy = 19 (appended in P1).</summary>
        public const int ImprovisedHeavyStyle = 19;

        private const string MeleeDataRoot = "Assets/01_Game/05_Combat/Weapons/Melee/";

        private static readonly MeleeWeaponDefault[] Rows =
        {
            // Katana: Blade 1H, Hip_L sheathedSlot 4 (LIVE Katana.asset). Weight INFERRED.
            new("weapon_katana", MeleeDataRoot + "Katana/Data/Katana.asset",
                MeleeDataRoot + "Katana/Data/Katana_WeaponData.asset",
                MeleeClass.Blade, false, 10, 1.2f, 1.70f, SwordSlashStyle, SwordHeavyAStyle,
                TakedownKind.Assassinate, MeleeHoldStyle.Melee1H, 4),
            // Fire_Axe: Blade 1H, Back. Weight INFERRED.
            new("weapon_fire_axe", MeleeDataRoot + "Fire_Axe/Data/Fire_Axe.asset",
                MeleeDataRoot + "Fire_Axe/Data/Fire_Axe_WeaponData.asset",
                MeleeClass.Blade, false, 15, 2.0f, 1.70f, SwordSlashStyle, SwordHeavyAStyle,
                TakedownKind.Assassinate, MeleeHoldStyle.Melee1H, 2),
            // SledgeHammer: Blunt 2H, Back. Weight INFERRED (draft's 4.5 kg example).
            new("weapon_sledgehammer", MeleeDataRoot + "SledgeHammer/Data/SledgeHammer.asset",
                MeleeDataRoot + "SledgeHammer/Data/SledgeHammer_WeaponData.asset",
                MeleeClass.Blunt, true, 40, 4.5f, 1.60f, BluntLightStyle, BluntHeavyStyle,
                TakedownKind.Knockout, MeleeHoldStyle.Melee2H, 2),
            // FryingPan: Improvised 1H, Hip_R. Weight INFERRED.
            new("weapon_fryingpan", MeleeDataRoot + "FryingPan/Data/FryingPan.asset",
                MeleeDataRoot + "FryingPan/Data/FryingPan_WeaponData.asset",
                MeleeClass.Improvised, false, 1, 0.8f, 1.55f, ImprovisedLightStyle, ImprovisedHeavyStyle,
                TakedownKind.None, MeleeHoldStyle.Melee1H, 3),
            // Pool_cue: Improvised 1H, Hip_R. Weight INFERRED.
            new("weapon_pool_cue", MeleeDataRoot + "Pool_cue/Data/Pool_cue.asset",
                MeleeDataRoot + "Pool_cue/Data/Pool_cue_WeaponData.asset",
                MeleeClass.Improvised, false, 10, 0.6f, 1.55f, ImprovisedLightStyle, ImprovisedHeavyStyle,
                TakedownKind.None, MeleeHoldStyle.Melee1H, 3)
        };

        /// <summary>All five rows; never mutated.</summary>
        public static MeleeWeaponDefault[] All => Rows;

        /// <summary>The row for a LIVE itemId, or the default value when the id is unknown.</summary>
        public static MeleeWeaponDefault For(string itemId)
        {
            for (var i = 0; i < Rows.Length; i++)
                if (Rows[i].ItemId == itemId)
                    return Rows[i];

            return default;
        }
    }
}
