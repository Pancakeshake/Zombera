// BakedBodyOutfitSidecarParser.cs
// The pure parse step behind BakedBodyOutfitTableBuilder: validates one civilian profile sidecar with
// ZombieSidecarReader and turns it into one runtime BakedBodyOutfitEntry. No Unity APIs: the caller
// supplies the JSON deserializer and the profile serializer, so the offline harness proves it too.

using System;
using System.Collections.Generic;
using System.Globalization;
using Zombera.AI;

namespace Zombera.Editor
{
    /// <summary>Pure civilian-sidecar to <see cref="BakedBodyOutfitEntry" /> conversion.</summary>
    public static class BakedBodyOutfitSidecarParser
    {
        /// <summary>
        ///     Parses one <c>Civilian_&lt;race&gt;_&lt;seed&gt;.profile.json</c> payload. The body id is the
        ///     sidecar's own <c>&lt;race&gt;_&lt;seed&gt;</c>, the same value the zombie twin records.
        /// </summary>
        public static bool TryParse(
            string json, Func<string, CivilianSidecar> deserialize,
            Func<CivilianProfileData, string> serializeProfile,
            out BakedBodyOutfitEntry entry, out string error)
        {
            entry = null;
            if (!ZombieSidecarReader.TryRead(json, deserialize, out var sidecar, out error)) return false;

            var appearance = serializeProfile != null ? serializeProfile(sidecar.profile) : null;
            if (string.IsNullOrEmpty(appearance))
            {
                error = "sidecar profile could not be serialized.";
                return false;
            }

            entry = Create(sidecar, appearance);
            error = string.Empty;
            return true;
        }

        private static BakedBodyOutfitEntry Create(CivilianSidecar sidecar, string appearance)
        {
            var slots = new List<string>();
            var recipes = new List<string>();
            var wardrobe = sidecar.wardrobe;
            for (var i = 0; i < wardrobe.Length; i++)
                AddWardrobeEntry(wardrobe[i], slots, recipes);

            var raceName = !string.IsNullOrEmpty(sidecar.profile.raceName)
                ? sidecar.profile.raceName
                : sidecar.race;

            return new BakedBodyOutfitEntry
            {
                bodyId = sidecar.race + "_" + sidecar.seed.ToString(CultureInfo.InvariantCulture),
                raceName = raceName ?? string.Empty,
                raceSuffix = WardrobeRecipeRules.RaceSuffix(raceName),
                slots = slots.ToArray(),
                recipeNames = recipes.ToArray(),
                appearanceJson = appearance
            };
        }

        // An entry without both halves is not a wearable pick; it is dropped rather than stored blank.
        private static void AddWardrobeEntry(SidecarWardrobeAsset asset, List<string> slots, List<string> recipes)
        {
            if (asset == null) return;
            if (string.IsNullOrEmpty(asset.slotName) || string.IsNullOrEmpty(asset.recipeName)) return;

            slots.Add(asset.slotName);
            recipes.Add(asset.recipeName);
        }
    }
}
