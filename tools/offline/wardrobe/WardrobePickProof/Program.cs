// Program.cs
// Offline proof for the crowd wardrobe picks (F13).
//
// Reads the recipe assets that exist ON DISK (names + wardrobeSlot + compatibleRaces only), applies the
// PRODUCTION rules (WardrobeRecipeRules.cs is linked, not copied), then replays the crowd pick over the 16
// bake seeds and prints the before/after outfit per civilian.
//
// The bake itself draws UnityEngine.Random after profile generation; this harness uses System.Random so its
// sequence differs. What it proves is the RULE OUTCOME: the filtered pools contain no denied/legacy item, the
// race suffix matches, the backpack/straps pair never both win, and Feet always lands on Camo_Boots_<M|F>.
//
// Exit 0 = every seed passed; 1 = a rule violation; 2 = bad input.
//
// Usage:
//   dotnet run --project tools\offline\wardrobe\WardrobePickProof -- A:\Zombera

using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using Zombera.Editor;

namespace Zombera.Offline.Wardrobe
{
    internal static class Program
    {
        private const string DefaultProject = @"A:\Zombera";
        private const string ClothingRoot = "Assets/01_Game/03_Characters/Clothing";
        private const string RecipeFileSuffix = "_Recipe.asset";
        private const string FeetSlot = "Feet";
        private const string Skipped = "SKIPPED";

        private static readonly int[] Seeds =
        {
            20261027, 20261028, 20261029, 20261030, 20261031, 20261032, 20261033, 20261034,
            20262027, 20262028, 20262029, 20262030, 20262031, 20262032, 20262033, 20262034
        };

        private static int _failures;

        private static int Main(string[] args)
        {
            var project = args.Length > 0 ? args[0] : DefaultProject;
            var reports = args.Length > 1 ? args[1] : Path.Combine(project, "artifacts", "uma-civilian");
            var clothing = Path.Combine(project, ClothingRoot.Replace('/', Path.DirectorySeparatorChar));
            if (!Directory.Exists(clothing))
            {
                Console.Error.WriteLine("clothing root not found: " + clothing);
                return 2;
            }

            var recipes = LoadRecipes(clothing);
            Console.WriteLine("project=" + project);
            Console.WriteLine("recipeAssets=" + recipes.Count);
            ReportPlayerPool(recipes);
            Console.WriteLine("note=picks use System.Random for a stable proof; the bake's Unity RNG sequence differs");
            Console.WriteLine();

            for (var i = 0; i < Seeds.Length; i++)
                CheckSeed(recipes, Seeds[i], reports);

            Console.WriteLine();
            Console.WriteLine(_failures == 0 ? "PROOF PASS" : "PROOF FAIL failures=" + _failures);
            return _failures == 0 ? 0 : 1;
        }

        // ------------------------------------------------------------------ player pool (unchanged at 17)

        private static void ReportPlayerPool(List<Recipe> recipes)
        {
            var names = new List<string>();
            for (var i = 0; i < recipes.Count; i++)
            {
                var recipe = recipes[i];
                if (recipe.Disabled || IsControlOrTest(recipe) || !IsGarmentSlot(recipe.Slot)) continue;
                if (WardrobeRecipeRules.IsDenied(recipe.Name)) continue;
                names.Add(recipe.Name);
            }

            names.Sort(StringComparer.Ordinal);
            Console.WriteLine("playerPoolEntries=" + names.Count);
            Console.WriteLine("playerPool=" + Join(names));
        }

        // ------------------------------------------------------------------ one civilian

        private static void CheckSeed(List<Recipe> recipes, int seed, string reports)
        {
            var race = seed >= 20262000 ? "HumanFemale" : "HumanMale";
            var pools = BuildCrowdPools(recipes, race);
            var slots = new List<string>(pools.Keys);
            slots.Sort(StringComparer.OrdinalIgnoreCase);

            var picks = new List<Recipe>();
            var chosen = new List<string>();
            var usedPaths = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            var entries = new List<string>();
            var random = new Random(seed);

            for (var i = 0; i < slots.Count; i++)
                PickSlot(slots[i], pools[slots[i]], race, random, picks, chosen, usedPaths, entries);

            Console.WriteLine("seed=" + seed + " race=" + race);
            Console.WriteLine("  before=" + ReadBefore(reports, seed));
            Console.WriteLine("  after=" + Join(entries));
            Console.WriteLine("  " + Validate(seed, race, picks));
        }

        private static void PickSlot(
            string slot, List<Recipe> pool, string race, Random random, List<Recipe> picks, List<string> chosen,
            HashSet<string> usedPaths, List<string> entries)
        {
            var candidates = new List<Recipe>();
            for (var i = 0; i < pool.Count; i++)
            {
                var recipe = pool[i];
                if (usedPaths.Contains(recipe.Path)) continue;
                if (WardrobeRecipeRules.ConflictsWith(recipe.Name, chosen)) continue;
                candidates.Add(recipe);
            }

            if (candidates.Count == 0 && string.Equals(slot, FeetSlot, StringComparison.OrdinalIgnoreCase))
                AddFeetFallback(pool, race, candidates);

            if (candidates.Count == 0)
            {
                entries.Add(slot + "=" + Skipped);
                return;
            }

            var picked = candidates[random.Next(candidates.Count)];
            picks.Add(picked);
            chosen.Add(picked.Name);
            usedPaths.Add(picked.Path);
            entries.Add(slot + "=" + picked.Name + "[pool=" + pool.Count + "]");
        }

        private static void AddFeetFallback(List<Recipe> pool, string race, List<Recipe> candidates)
        {
            var fallback = WardrobeRecipeRules.FeetFallbackName(race);
            for (var i = 0; i < pool.Count; i++)
            {
                if (!string.Equals(WardrobeRecipeRules.ToItemName(pool[i].Name), fallback,
                        StringComparison.OrdinalIgnoreCase)) continue;

                candidates.Add(pool[i]);
                return;
            }
        }

        // ------------------------------------------------------------------ validation

        private static string Validate(int seed, string race, List<Recipe> picks)
        {
            var feet = 0;
            var denied = 0;
            var wrongFeet = 0;
            var conflicts = 0;
            for (var i = 0; i < picks.Count; i++)
            {
                var name = picks[i].Name;
                if (WardrobeRecipeRules.IsDenied(name) || WardrobeRecipeRules.IsCrowdTemporarilyDenied(name)) denied++;
                if (string.Equals(picks[i].Slot, FeetSlot, StringComparison.OrdinalIgnoreCase))
                {
                    feet++;
                    if (!WardrobeRecipeRules.IsValidFeet(name, race) ||
                        !string.Equals(WardrobeRecipeRules.ToItemName(name),
                            WardrobeRecipeRules.FeetFallbackName(race), StringComparison.OrdinalIgnoreCase))
                        wrongFeet++;
                }

                var earlier = new List<string>(i);
                for (var j = 0; j < i; j++) earlier.Add(picks[j].Name);
                if (WardrobeRecipeRules.ConflictsWith(name, earlier)) conflicts++;
            }

            var ok = feet == 1 && denied == 0 && wrongFeet == 0 && conflicts == 0;
            if (!ok) _failures++;

            return "feet=" + feet + " validFeet=" + (feet - wrongFeet) + " denied=" + denied +
                   " pairConflicts=" + conflicts + " -> " + (ok ? "PASS" : "FAIL seed=" + seed);
        }

        // ------------------------------------------------------------------ pools

        private static Dictionary<string, List<Recipe>> BuildCrowdPools(List<Recipe> recipes, string race)
        {
            var pools = new Dictionary<string, List<Recipe>>(StringComparer.OrdinalIgnoreCase);
            var fallback = (Recipe)null;
            for (var i = 0; i < recipes.Count; i++)
            {
                var recipe = recipes[i];
                if (recipe.Disabled || IsControlOrTest(recipe) || !IsGarmentSlot(recipe.Slot)) continue;
                if (!IsCompatibleRace(recipe, race)) continue;

                if (string.Equals(WardrobeRecipeRules.ToItemName(recipe.Name),
                        WardrobeRecipeRules.FeetFallbackName(race), StringComparison.OrdinalIgnoreCase))
                    fallback = recipe;
                if (!WardrobeRecipeRules.IsAllowedForCrowd(recipe.Name, race)) continue;

                if (!pools.TryGetValue(recipe.Slot, out var pool))
                {
                    pool = new List<Recipe>();
                    pools[recipe.Slot] = pool;
                }

                pool.Add(recipe);
            }

            foreach (var pool in pools.Values)
                pool.Sort((left, right) => string.CompareOrdinal(left.Name, right.Name));

            EnsureFeetPool(pools, fallback);
            return pools;
        }

        private static void EnsureFeetPool(Dictionary<string, List<Recipe>> pools, Recipe fallback)
        {
            if (pools.TryGetValue(FeetSlot, out var feet) && feet.Count > 0) return;
            if (fallback == null) return;

            if (feet == null)
            {
                feet = new List<Recipe>();
                pools[FeetSlot] = feet;
            }

            feet.Add(fallback);
        }

        private static bool IsCompatibleRace(Recipe recipe, string race)
        {
            if (recipe.Races.Count == 0) return true;

            for (var i = 0; i < recipe.Races.Count; i++)
                if (string.Equals(recipe.Races[i], race, StringComparison.OrdinalIgnoreCase))
                    return true;

            return false;
        }

        private static bool IsGarmentSlot(string slot)
        {
            if (string.IsNullOrEmpty(slot)) return false;
            if (string.Equals(slot, "None", StringComparison.OrdinalIgnoreCase)) return false;
            if (string.Equals(slot, "Hair", StringComparison.OrdinalIgnoreCase)) return false;

            return !string.Equals(slot, "Beard", StringComparison.OrdinalIgnoreCase);
        }

        private static bool IsControlOrTest(Recipe recipe)
        {
            if (!string.IsNullOrEmpty(recipe.Name) &&
                recipe.Name.IndexOf("_Control", StringComparison.OrdinalIgnoreCase) >= 0)
                return true;

            var segments = recipe.RelativePath.Split('/');
            for (var i = 0; i < segments.Length - 1; i++)
            {
                if (segments[i].IndexOf("control", StringComparison.OrdinalIgnoreCase) >= 0) return true;
                if (segments[i].IndexOf("test", StringComparison.OrdinalIgnoreCase) >= 0) return true;
            }

            return false;
        }

        // ------------------------------------------------------------------ disk parsing

        private static List<Recipe> LoadRecipes(string clothing)
        {
            var files = Directory.GetFiles(clothing, "*" + RecipeFileSuffix, SearchOption.AllDirectories);
            Array.Sort(files, StringComparer.Ordinal);
            var recipes = new List<Recipe>(files.Length);
            for (var i = 0; i < files.Length; i++)
            {
                var lines = File.ReadAllLines(files[i]);
                var name = Field(lines, "m_Name");
                if (string.IsNullOrEmpty(name)) continue;

                recipes.Add(new Recipe
                {
                    Name = name,
                    Slot = Field(lines, "wardrobeSlot") ?? string.Empty,
                    Disabled = Field(lines, "disabled") == "1",
                    Races = ListField(lines, "compatibleRaces"),
                    Path = files[i],
                    RelativePath = Relative(clothing, files[i])
                });
            }

            return recipes;
        }

        private static string Relative(string root, string path)
        {
            var full = System.IO.Path.GetFullPath(path);
            var prefix = System.IO.Path.GetFullPath(root).TrimEnd(System.IO.Path.DirectorySeparatorChar) +
                         System.IO.Path.DirectorySeparatorChar;
            var relative = full.StartsWith(prefix, StringComparison.OrdinalIgnoreCase)
                ? full.Substring(prefix.Length)
                : full;
            return relative.Replace('\\', '/');
        }

        private static string Field(string[] lines, string name)
        {
            var prefix = "  " + name + ":";
            for (var i = 0; i < lines.Length; i++)
            {
                var line = lines[i].TrimEnd('\r');
                if (!line.StartsWith(prefix, StringComparison.Ordinal)) continue;
                return Unquote(line.Substring(prefix.Length).Trim());
            }

            return null;
        }

        private static List<string> ListField(string[] lines, string name)
        {
            var values = new List<string>();
            var prefix = "  " + name + ":";
            var index = -1;
            for (var i = 0; i < lines.Length; i++)
            {
                if (!lines[i].TrimEnd('\r').StartsWith(prefix, StringComparison.Ordinal)) continue;
                index = i;
                break;
            }

            if (index < 0) return values;

            var inline = lines[index].TrimEnd('\r').Substring(prefix.Length).Trim();
            if (inline.Length > 0)
            {
                if (inline == "[]") return values;
                if (inline.StartsWith("[", StringComparison.Ordinal))
                {
                    var inner = inline.Trim('[', ']').Trim();
                    if (inner.Length == 0) return values;
                    var parts = inner.Split(',');
                    for (var i = 0; i < parts.Length; i++)
                    {
                        var value = Unquote(parts[i].Trim());
                        if (value.Length > 0) values.Add(value);
                    }
                }
                else
                {
                    values.Add(Unquote(inline));
                }

                return values;
            }

            for (var i = index + 1; i < lines.Length; i++)
            {
                var line = lines[i].TrimEnd('\r');
                if (line.StartsWith("  - ", StringComparison.Ordinal))
                {
                    values.Add(Unquote(line.Substring(4).Trim()));
                    continue;
                }

                if (line.Trim().Length == 0) continue;
                break;
            }

            return values;
        }

        private static string Unquote(string value)
        {
            return value.Trim().Trim('"', '\'');
        }

        // ------------------------------------------------------------------ report before

        private static string ReadBefore(string reports, int seed)
        {
            var path = Path.Combine(reports, "bake-" + seed + ".txt");
            if (!File.Exists(path)) return "(no report)";

            var entries = new List<string>();
            var lines = File.ReadAllLines(path);
            for (var i = 0; i < lines.Length; i++)
            {
                var line = lines[i].TrimEnd('\r');
                if (!line.StartsWith("  outfit[", StringComparison.Ordinal)) continue;

                var close = line.IndexOf(']');
                var equals = line.IndexOf('=', close + 1);
                if (close < 0 || equals < 0) continue;
                var slot = line.Substring("  outfit[".Length, close - "  outfit[".Length);
                var value = line.Substring(equals + 1).Trim();
                var detail = value.IndexOf(" (", StringComparison.Ordinal);
                if (detail >= 0) value = value.Substring(0, detail);
                if (value.StartsWith(Skipped, StringComparison.Ordinal)) value = Skipped;
                entries.Add(slot + "=" + value);
            }

            return entries.Count == 0 ? "(no outfit lines)" : Join(entries);
        }

        private static string Join(List<string> values)
        {
            var builder = new StringBuilder();
            for (var i = 0; i < values.Count; i++)
            {
                if (i > 0) builder.Append('|');
                builder.Append(values[i]);
            }

            return builder.ToString();
        }

        private sealed class Recipe
        {
            public string Name;
            public string Slot;
            public string Path;
            public string RelativePath;
            public bool Disabled;
            public List<string> Races;
        }
    }
}
