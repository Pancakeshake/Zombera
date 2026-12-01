// GodotWildlifeModels.cs — G43 species catalog, butcher yields, and coastal fishing table (pure data).
// Matches Cody's licensed "Assets/Animal pack deluxe" roster. No Godot nodes, no GPU.
using Godot;

namespace Zombera.GodotSpike.Wildlife
{
    public enum WildlifeBiome { Forest, Farmland, Coast }
    public enum WildlifeTemperament { Prey, Predator, Livestock }
    public enum WildlifeSpecies { Deer, Bear, Wolf, WildBoar, WildRabbit, Cattle, Goat, Pig, Chicken, Crab }

    public readonly struct ButcherYield
    {
        public readonly string Item; public readonly int Qty;
        public ButcherYield(string item, int qty) { Item = item; Qty = qty; }
    }

    public readonly struct WildlifeDef
    {
        public readonly WildlifeSpecies Species;
        public readonly WildlifeBiome Biome;
        public readonly WildlifeTemperament Temperament;
        public readonly float Speed, Hp, Damage;
        public readonly Color Tint;
        public readonly ButcherYield[] Yields;

        public WildlifeDef(WildlifeSpecies s, WildlifeBiome b, WildlifeTemperament t,
            float speed, float hp, float damage, Color tint, ButcherYield[] yields)
        { Species = s; Biome = b; Temperament = t; Speed = speed; Hp = hp; Damage = damage; Tint = tint; Yields = yields; }
    }

    public readonly struct FishDef
    {
        public readonly string Name; public readonly float BiteSeconds, Weight;
        public FishDef(string name, float biteSeconds, float weight) { Name = name; BiteSeconds = biteSeconds; Weight = weight; }
    }

    // Static catalog. Yields always include meat and/or hide/leather/feathers so hunting pays out.
    public static class WildlifeCatalog
    {
        private static ButcherYield[] Y(params ButcherYield[] y) => y;
        private static ButcherYield I(string item, int qty) => new ButcherYield(item, qty);

        public static readonly WildlifeDef[] Species =
        {
            new WildlifeDef(WildlifeSpecies.Deer,      WildlifeBiome.Forest,   WildlifeTemperament.Prey,      7.5f, 40f,  4f,  new Color(0.55f, 0.38f, 0.22f), new[] { new ButcherYield("RawVenison", 2), new ButcherYield("Hide", 1) }),
            new WildlifeDef(WildlifeSpecies.Bear,      WildlifeBiome.Forest,   WildlifeTemperament.Predator,  6.0f, 120f, 26f, new Color(0.25f, 0.17f, 0.12f), new[] { new ButcherYield("RawVenison", 3), new ButcherYield("Hide", 2) }),
            new WildlifeDef(WildlifeSpecies.Wolf,      WildlifeBiome.Forest,   WildlifeTemperament.Predator,  8.5f, 55f,  16f, new Color(0.45f, 0.45f, 0.48f), new[] { new ButcherYield("RawVenison", 1), new ButcherYield("Hide", 1) }),
            new WildlifeDef(WildlifeSpecies.WildBoar,  WildlifeBiome.Forest,   WildlifeTemperament.Predator,  7.0f, 70f,  14f, new Color(0.30f, 0.24f, 0.20f), new[] { new ButcherYield("RawPork", 2), new ButcherYield("Hide", 1) }),
            new WildlifeDef(WildlifeSpecies.WildRabbit,WildlifeBiome.Forest,   WildlifeTemperament.Prey,      6.5f, 12f,  1f,  new Color(0.70f, 0.64f, 0.55f), new[] { new ButcherYield("RawVenison", 1), new ButcherYield("Hide", 1) }),
            new WildlifeDef(WildlifeSpecies.Cattle,    WildlifeBiome.Farmland, WildlifeTemperament.Livestock, 4.0f, 90f,  6f,  new Color(0.60f, 0.42f, 0.30f), new[] { new ButcherYield("RawBeef", 4), new ButcherYield("Leather", 2) }),
            new WildlifeDef(WildlifeSpecies.Goat,      WildlifeBiome.Farmland, WildlifeTemperament.Livestock, 5.0f, 45f,  4f,  new Color(0.78f, 0.74f, 0.68f), new[] { new ButcherYield("RawBeef", 1), new ButcherYield("Leather", 1) }),
            new WildlifeDef(WildlifeSpecies.Pig,       WildlifeBiome.Farmland, WildlifeTemperament.Livestock, 4.5f, 60f,  5f,  new Color(0.85f, 0.65f, 0.63f), new[] { new ButcherYield("RawPork", 3), new ButcherYield("Leather", 1) }),
            new WildlifeDef(WildlifeSpecies.Chicken,   WildlifeBiome.Farmland, WildlifeTemperament.Livestock, 3.5f, 8f,   1f,  new Color(0.90f, 0.88f, 0.80f), new[] { new ButcherYield("Poultry", 1), new ButcherYield("Feathers", 2) }),
            new WildlifeDef(WildlifeSpecies.Crab,      WildlifeBiome.Coast,    WildlifeTemperament.Prey,      2.5f, 10f,  2f,  new Color(0.72f, 0.33f, 0.28f), new[] { new ButcherYield("Crab", 1), new ButcherYield("Hide", 1) }),
        };

        public static WildlifeDef Def(WildlifeSpecies s) => Species[(int)s];

        public static string GlbIdFor(WildlifeSpecies s) => s switch
        {
            WildlifeSpecies.Deer => "deer",
            WildlifeSpecies.Bear => "bear",
            WildlifeSpecies.Wolf => "wolf",
            WildlifeSpecies.WildBoar => "wildboar",
            WildlifeSpecies.WildRabbit => "wildrabbit",
            WildlifeSpecies.Cattle => "cattle",
            WildlifeSpecies.Goat => "goat",
            WildlifeSpecies.Pig => "pig",
            WildlifeSpecies.Chicken => "chicken",
            WildlifeSpecies.Crab => "crab",
            _ => "deer"
        };

        public static float TargetHeightM(WildlifeSpecies s) => s switch
        {
            WildlifeSpecies.Deer => 1.45f,
            WildlifeSpecies.Bear => 1.25f,
            WildlifeSpecies.Wolf => 0.76f,
            WildlifeSpecies.WildBoar => 0.78f,
            WildlifeSpecies.WildRabbit => 0.36f,
            WildlifeSpecies.Cattle => 1.48f,
            WildlifeSpecies.Goat => 0.95f,
            WildlifeSpecies.Pig => 0.78f,
            WildlifeSpecies.Chicken => 0.42f,
            WildlifeSpecies.Crab => 0.16f,
            _ => 1.0f
        };

        // Coastal + river fishing catch table.
        public static readonly FishDef[] FishTable =
        {
            new FishDef("Bass",    2.0f, 1.4f),
            new FishDef("Trout",   2.5f, 0.9f),
            new FishDef("Snapper", 3.0f, 2.2f),
            new FishDef("Crab",    1.5f, 0.6f),
        };
    }
}
