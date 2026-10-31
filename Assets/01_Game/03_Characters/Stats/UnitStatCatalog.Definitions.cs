namespace Zombera.Characters
{
    public static partial class UnitStatCatalog
    {
        // A new stat adds one UnitStatKey / UnitSkillType member pair and one row here, in ascending
        // key order. Ids follow the skill id registry. A base row uses baseKey; Unarmed and Archery
        // will use seedFrom; combat rows set sharedXpCurve: true. The table ships empty so nothing
        // changes in play until a stat's gameplay lands.
        private static readonly UnitStatDefinition[] _productionDefinitions =
        {
            new(UnitStatKey.Riding, "Riding", FieldCategory,
                "Handling, gallop speed and crash safety on horseback.",
                "How to level: ride a horse at a trot or faster.",
                sharedXpCurve: true)
        };
    }
}
