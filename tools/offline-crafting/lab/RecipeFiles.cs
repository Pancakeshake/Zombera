// Loads the SHIPPED recipe catalogs through C0's RecipeCatalog.Parse (never a fixture or a copy).
using System;
using System.Collections.Generic;
using System.IO;
using Zombera.Crafting;

namespace Zombera.OfflineCrafting.Lab
{
    public sealed class RecipeFiles
    {
        public RecipeCatalog Active = new RecipeCatalog();
        public List<string> ActiveErrors = new List<string>();
        public RecipeCatalog Blocked = new RecipeCatalog();
        public List<string> BlockedErrors = new List<string>();
        public bool HasBlockedFile;

        public int totalRecipeCount
        {
            get { return Active.Count + Blocked.Count; }
        }

        public static RecipeFiles Load()
        {
            var files = new RecipeFiles();
            files.Active = RecipeCatalog.Parse(File.ReadAllText(LabPaths.RecipesJson), out files.ActiveErrors);
            if (File.Exists(LabPaths.BlockedRecipesJson))
            {
                files.HasBlockedFile = true;
                files.Blocked = RecipeCatalog.Parse(
                    File.ReadAllText(LabPaths.BlockedRecipesJson), out files.BlockedErrors);
            }

            return files;
        }

        public List<RecipeDef> AllRecipes()
        {
            var all = new List<RecipeDef>();
            all.AddRange(Active.All);
            all.AddRange(Blocked.All);
            return all;
        }

        public List<string> RecipeParseErrors()
        {
            var errors = new List<string>();
            for (var i = 0; i < ActiveErrors.Count; i++)
            {
                errors.Add("recipes.json: " + ActiveErrors[i]);
            }

            for (var i = 0; i < BlockedErrors.Count; i++)
            {
                errors.Add("recipes.blocked.json: " + BlockedErrors[i]);
            }

            return errors;
        }
    }
}
