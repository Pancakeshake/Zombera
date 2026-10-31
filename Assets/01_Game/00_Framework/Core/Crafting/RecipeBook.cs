// Squad-shared recipe knowledge (PLAN.md §6): unlocks, locked-state hints and stable save state.
using System;
using System.Collections.Generic;
using Zombera.Characters;
using Zombera.Core;

namespace Zombera.Crafting
{
    public sealed class RecipeBook
    {
        private readonly HashSet<string> _known = new HashSet<string>(StringComparer.Ordinal);
        private readonly Dictionary<string, string> _sources = new Dictionary<string, string>(StringComparer.Ordinal);

        public int Count
        {
            get { return _known.Count; }
        }

        public bool IsKnown(string recipeId)
        {
            return !string.IsNullOrEmpty(recipeId) && _known.Contains(recipeId);
        }

        public bool Learn(string recipeId, string source)
        {
            if (string.IsNullOrEmpty(recipeId))
            {
                return false;
            }

            var added = _known.Add(recipeId);
            _sources[recipeId] = source ?? "";
            return added;
        }

        public string SourceOf(string recipeId)
        {
            if (string.IsNullOrEmpty(recipeId))
            {
                return null;
            }

            string source;
            return _sources.TryGetValue(recipeId, out source) ? source : null;
        }

        public int LearnStarters(RecipeCatalog catalog)
        {
            if (catalog == null)
            {
                return 0;
            }

            var learned = 0;
            for (var i = 0; i < catalog.All.Count; i++)
            {
                var recipe = catalog.All[i];
                if (recipe.Discovery.Kind != DiscoveryKind.Starter)
                {
                    continue;
                }

                if (Learn(recipe.Id, "Starter"))
                {
                    learned++;
                }
            }

            return learned;
        }

        public int LevelUnlocks(RecipeCatalog catalog, float level)
        {
            if (catalog == null)
            {
                return 0;
            }

            var learned = 0;
            for (var i = 0; i < catalog.All.Count; i++)
            {
                var recipe = catalog.All[i];
                if (recipe.Discovery.Kind != DiscoveryKind.Level || recipe.MinLevel > level)
                {
                    continue;
                }

                if (Learn(recipe.Id, "Level"))
                {
                    learned++;
                }
            }

            return learned;
        }

        /// <summary>One roll per salvage: p = 0.15 + 0.35 * Eased(level).</summary>
        public bool TryExperimentReveal(RecipeCatalog catalog, string recipeId, float level, IRandomSource random)
        {
            if (catalog == null || random == null || string.IsNullOrEmpty(recipeId))
            {
                return false;
            }

            if (IsKnown(recipeId))
            {
                return false;
            }

            RecipeDef recipe;
            if (!catalog.TryGet(recipeId, out recipe))
            {
                return false;
            }

            var chance = 0.15f + (0.35f * SkillProgressionCurve.Eased(level));
            if (random.NextFloat01() >= chance)
            {
                return false;
            }

            Learn(recipeId, "Experiment");
            return true;
        }

        /// <summary>Locked-row hint, or null when the row is known / has no discoverable source.</summary>
        public string LockedHint(RecipeDef recipe)
        {
            if (recipe == null || IsKnown(recipe.Id))
            {
                return null;
            }

            switch (recipe.Discovery.Kind)
            {
                case DiscoveryKind.Book:
                    return "Book: " + recipe.Discovery.Arg;
                case DiscoveryKind.Teach:
                    return "Teach: " + recipe.Discovery.Arg;
                case DiscoveryKind.Experiment:
                    return "Experiment";
                case DiscoveryKind.Level:
                    return "Level " + recipe.MinLevel;
                default:
                    return null;
            }
        }

        /// <summary>Sorted ordinal list so the save file is stable across runs.</summary>
        public List<string> ToSaveState()
        {
            var state = new List<string>(_known);
            state.Sort(StringComparer.Ordinal);
            return state;
        }

        public void LoadState(IEnumerable<string> state)
        {
            _known.Clear();
            _sources.Clear();
            if (state == null)
            {
                return;
            }

            foreach (var id in state)
            {
                Learn(id, "Load");
            }
        }
    }
}
