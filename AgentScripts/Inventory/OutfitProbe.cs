using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using UMA.CharacterSystem;
using UnityEngine;
using Zombera.Characters;
using Zombera.Core;

namespace Zombera.AgentProbes
{
    /// <summary>
    ///     Fresh-spawn outfit probe (play mode): reports the wardrobe a new-game player is wearing and whether it is
    ///     clean. Read-only — it changes no slot, builds nothing and writes no save, profile or PlayerPrefs.
    /// </summary>
    public static class OutfitProbe
    {
        private const string OutFile = "artifacts/inventory-probe/outfit.txt";
        private static readonly string[] RequiredSlots = { "Chest", "Legs", "Feet" };
        private static readonly string[] ForbiddenPrefixes = { "Police", "Swat", "Hazmat", "Military", "Camo_Hat" };
        private static readonly string[] SelectionSlots = { "Chest", "Legs", "Feet", "Helmet", "Cape", "Shoulders" };

        public static string Read()
        {
            if (!Application.isPlaying) return "OUTFIT refused playing=False";
            var player = Player();
            if (player == null) return "OUTFIT refused no-player";
            var avatar = player.GetComponentInChildren<DynamicCharacterAvatar>(true);
            if (avatar == null) return "OUTFIT refused no-avatar";

            var recipes = avatar.WardrobeRecipes;
            var slots = new List<string>(recipes.Count);
            var forbidden = 0;
            foreach (var entry in recipes)
            {
                var recipe = entry.Value != null ? entry.Value.name : string.Empty;
                slots.Add(entry.Key + ":" + recipe);
                if (StartsForbidden(recipe)) forbidden++;
            }

            slots.Sort(StringComparer.Ordinal);
            var missing = new List<string>(RequiredSlots.Length);
            foreach (var slot in RequiredSlots)
                if (!recipes.TryGetValue(slot, out var recipe) || recipe == null) missing.Add(slot);

            var json = CharacterSelectionState.SelectedAppearanceProfileJson ?? string.Empty;
            var garments = 0;
            foreach (var slot in SelectionSlots)
                if (json.IndexOf("\"slotName\":\"" + slot + "\"", StringComparison.Ordinal) >= 0) garments++;

            var pass = forbidden == 0 && missing.Count == 0 && garments == 0;
            var line = "OUTFIT race=" + (avatar.activeRace != null ? avatar.activeRace.name : "none") +
                       " slots=" + string.Join(",", slots) +
                       " forbidden=" + forbidden +
                       " missing=" + (missing.Count == 0 ? "none" : string.Join(",", missing)) +
                       " selectionGarments=" + garments +
                       " result=" + (pass ? "PASS" : "FAIL");
            Write(line);
            return line;
        }

        private static bool StartsForbidden(string recipe) =>
            Array.Exists(ForbiddenPrefixes, prefix => recipe.StartsWith(prefix, StringComparison.OrdinalIgnoreCase));

        private static void Write(string line)
        {
            var path = Path.Combine(Directory.GetParent(Application.dataPath).FullName, OutFile);
            Directory.CreateDirectory(Path.GetDirectoryName(path));
            File.AppendAllText(path, line + "\n", new UTF8Encoding(false));
        }

        private static Unit Player()
        {
            foreach (var unit in UnityEngine.Object.FindObjectsByType<Unit>(FindObjectsInactive.Exclude, FindObjectsSortMode.None))
                if (unit.Role == UnitRole.Player) return unit;
            return null;
        }
    }
}
