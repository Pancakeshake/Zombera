namespace Zombera.Characters
{
    public static partial class UnitStatCatalog
    {
        // A new stat adds one UnitStatKey / UnitSkillType member pair and one row here, in ascending
        // key order. Ids follow the skill id registry. A base row uses baseKey; Unarmed and Archery
        // will use seedFrom; combat rows set sharedXpCurve: true.
        private static readonly UnitStatDefinition[] _productionDefinitions =
        {
            new(UnitStatKey.Pistols, "Pistols", CombatCategory,
                "Accuracy, recoil and reload with pistols and SMGs.",
                "How to level: Land hits with pistols and SMGs.",
                baseKey: UnitStatKey.Shooting, sharedXpCurve: true),

            new(UnitStatKey.Rifles, "Rifles", CombatCategory,
                "Accuracy, recoil and reload with rifles, machine guns and the rocket rifle.",
                "How to level: Land hits with rifles, machine guns and the rocket rifle.",
                baseKey: UnitStatKey.Shooting, sharedXpCurve: true),

            new(UnitStatKey.Shotguns, "Shotguns", CombatCategory,
                "Accuracy, recoil and reload with shotguns.",
                "How to level: Land hits with shotguns.",
                baseKey: UnitStatKey.Shooting, sharedXpCurve: true),

            new(UnitStatKey.Blades, "Blades", CombatCategory,
                "Accuracy, blocking, swing speed and swing stamina with blades.",
                "How to level: Land hits with blades.",
                baseKey: UnitStatKey.Melee, sharedXpCurve: true),

            new(UnitStatKey.Blunt, "Blunt", CombatCategory,
                "Accuracy, blocking, swing speed and swing stamina with blunt weapons.",
                "How to level: Land hits with blunt weapons.",
                baseKey: UnitStatKey.Melee, sharedXpCurve: true),

            new(UnitStatKey.Riding, "Riding", FieldCategory,
                "Handling, gallop speed and crash safety on horseback.",
                "How to level: ride a horse at a trot or faster.",
                sharedXpCurve: true),

            new(UnitStatKey.Farming, "Farming", FieldCategory, "Crop yield.",
                "How to level: farm jobs.")
        };
    }
}
