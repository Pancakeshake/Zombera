// BuildingKitMatcher.Tables.cs — the matcher's static tables, copied verbatim from building-kit-matcher.js.

using System.Collections.Generic;
using Godot;

namespace Zombera.GodotSpike
{
    public static partial class BuildingKitMatcher
    {
        public static readonly string[] UseNames =
        {
            "house", "store", "warehouse", "office", "servo", "supermarket", "school", "pub", "church", "fire station",
            "clinic", "post office", "pharmacy", "police", "substation", "hardware", "town hall", "library", "hospital",
            "park", "water tower", "other",
        };

        private static readonly Dictionary<string, string[]> KitByUse = new()
        {
            ["house"] = new[] { "house-*", "townhouse-*", "semi-detached-pair" },
            ["store"] = new[] { "corner-shop", "bakery", "butcher", "newsagent", "cafe", "bottle-shop", "clothing-shop", "gun-store", "diner", "takeaway", "restaurant", "drive-through-food" },
            ["warehouse"] = new[] { "warehouse", "grain-store", "cold-store", "packing-shed", "recycling-shed", "self-storage", "council-depot", "factory", "print-works", "brewery", "garage-workshop", "mechanic" },
            ["office"] = new[] { "office", "office-tower", "bus-depot-office", "bank", "bank-2", "hotel", "motel" },
            ["servo"] = new[] { "gas-station" },
            ["supermarket"] = new[] { "supermarket", "shopping-mall" },
            ["school"] = new[] { "high-school", "kindergarten" },
            ["pub"] = new[] { "pub", "neighbourhood-bar", "nightclub" },
            ["church"] = new[] { "church" },
            ["fire station"] = new[] { "fire-station" },
            ["clinic"] = new[] { "clinic", "dental-surgery", "vet-clinic" },
            ["post office"] = new[] { "post-office" },
            ["pharmacy"] = new[] { "pharmacy" },
            ["police"] = new[] { "police" },
            ["substation"] = new[] { "substation-building" },
            ["hardware"] = new[] { "hardware-store", "garden-centre" },
            ["town hall"] = new[] { "town-hall", "community-hall", "courthouse" },
            ["library"] = new[] { "library" },
            ["hospital"] = new[] { "hospital" },
            ["park"] = new[] { "garden-shed", "carport-store", "house-tiny" },
            ["water tower"] = new[] { "substation-building", "grain-store", "water-treatment" },
            ["other"] = new[] { "house-cottage", "corner-shop", "warehouse" },
        };

        private static readonly string[] TallRes = { "apartment-tower-24", "apartment-tower-twenty", "apartment-tower", "apartment-stepped", "apartment-t-block", "office-tower", "skyscraper" };
        private static readonly string[] MidRes = { "apartment-t-block", "apartment-stepped", "apartment-court-seven", "apartment-l-block", "apartment-2", "apartment" };
        private static readonly string[] TinyRes = { "garden-shed", "house-tiny", "carport-store", "shed" };
        private static readonly string[] TallOff = { "skyscraper", "office-tower", "apartment-stepped", "apartment-t-block", "apartment-tower-24" };
        private static readonly string[] MidOff = { "office-tower", "apartment-stepped", "office", "hotel", "apartment-court-seven" };

        // RES_WALL_TINTS: 0 neutral, 1-6 residential, 7-12 towers.
        public static readonly Color[] WallTints =
        {
            new(1f, 1f, 1f),
            new(1.08f, 1.01f, 0.87f), new(0.88f, 0.93f, 1.01f), new(1.09f, 0.92f, 0.77f),
            new(1.08f, 0.97f, 0.82f), new(0.90f, 0.99f, 0.88f), new(1.06f, 0.90f, 0.84f),
            new(1.14f, 1.07f, 0.92f), new(0.74f, 0.82f, 0.94f), new(1.15f, 0.87f, 0.72f),
            new(1.03f, 0.95f, 0.85f), new(0.68f, 0.71f, 0.75f), new(1.10f, 1.02f, 0.82f),
        };
    }
}
