// `validate`: parse the SHIPPED catalogs through C0, then check defIds/tags, discovery paths,
// Level rows and station tiers, plus the salvage table's prop-role tuning.
using System;
using System.Collections.Generic;
using System.Globalization;
using Zombera.Crafting;

namespace Zombera.OfflineCrafting.Lab
{
    public sealed class ValidateReport
    {
        public RecipeFiles Recipes;
        public ItemTagCatalog Tags;
        public SalvageCatalog Salvage;
        public StationScanReport Stations;
        public List<string> ParseErrors = new List<string>();
        public List<string> UnknownDefIds = new List<string>();
        public List<string> UnknownTags = new List<string>();
        // Blocked rows are intentionally allowed to name items that do not exist yet; report, don't fail.
        public List<string> BlockedUnknownDefIds = new List<string>();
        public List<string> BlockedUnknownTags = new List<string>();
        public List<string> CookSkillWarnings = new List<string>();
        public List<string> NoDiscovery = new List<string>();
        public List<string> LevelZero = new List<string>();
        public List<string> StationTooHigh = new List<string>();
        public List<string> DuplicateIds = new List<string>();
        public List<string> SalvageIssues = new List<string>();

        public bool Pass
        {
            get
            {
                return ParseErrors.Count == 0
                       && UnknownDefIds.Count == 0
                       && UnknownTags.Count == 0
                       && NoDiscovery.Count == 0
                       && LevelZero.Count == 0
                       && StationTooHigh.Count == 0
                       && DuplicateIds.Count == 0
                       && SalvageIssues.Count == 0;
            }
        }
    }

    public static class ValidateCommand
    {
        private static readonly string[] RequiredRoles =
        {
            "Seating", "Table", "Casegood", "Appliance", "Storage", "Decor", "Accessory", "Sanitary"
        };

        private static readonly string[] RequiredSalvageTags = { "garment", "blade", "blunt", "firearm" };

        public static CommandResult Run()
        {
            var report = new ValidateReport();
            report.Recipes = RecipeFiles.Load();
            report.Tags = ItemTagCatalog.Load(LabPaths.ItemTagsJson);
            report.Salvage = SalvageCatalog.Load(LabPaths.SalvageJson);
            report.Stations = StationScanCommand.Scan();

            report.ParseErrors.AddRange(report.Recipes.RecipeParseErrors());
            report.ParseErrors.AddRange(report.Tags.Errors);
            report.ParseErrors.AddRange(report.Salvage.Errors);

            CheckRecipes(report);
            CheckSalvage(report);
            CheckDuplicateIds(report);
            WriteReport(report);

            var summary = "validate " + (report.Pass ? "PASS" : "FAIL")
                + " recipes=" + report.Recipes.Active.Count
                + " blocked=" + report.Recipes.Blocked.Count
                + " errors=" + report.ParseErrors.Count
                + " unknownDefs=" + report.UnknownDefIds.Count
                + " unknownTags=" + report.UnknownTags.Count
                + " cookWarnings=" + report.CookSkillWarnings.Count
                + " blockedUnknownDefs=" + report.BlockedUnknownDefIds.Count
                + " blockedUnknownTags=" + report.BlockedUnknownTags.Count
                + " noDiscovery=" + report.NoDiscovery.Count
                + " levelZero=" + report.LevelZero.Count
                + " stationTier=" + report.StationTooHigh.Count
                + " duplicates=" + report.DuplicateIds.Count
                + " salvageIssues=" + report.SalvageIssues.Count
                + " stations=" + report.Stations.Matches.Count + "/" + report.Stations.NearMisses.Count;
            return CommandResult.Create("validate", report.Pass, summary);
        }

        private static void CheckRecipes(ValidateReport report)
        {
            for (var pass = 0; pass < 2; pass++)
            {
                var catalog = pass == 0 ? report.Recipes.Active : report.Recipes.Blocked;
                var blocked = pass != 0;
                for (var i = 0; i < catalog.All.Count; i++)
                {
                    CheckRecipe(report, catalog.All[i], blocked);
                }
            }
        }

        private static void CheckRecipe(ValidateReport report, RecipeDef recipe, bool blocked)
        {
            for (var i = 0; i < recipe.Inputs.Count; i++)
            {
                var line = recipe.Inputs[i];
                if (line.UsesTag)
                {
                    if (!report.Tags.TagExists(line.Tag))
                    {
                        AddUnknownTag(report, blocked,
                            recipe.Id + ": input tag '" + line.Tag + "' is not carried by any proposed item");
                    }
                }
                else if (!report.Tags.TryGet(line.DefId, out _))
                {
                    AddUnknownDef(report, blocked,
                        recipe.Id + ": input defId '" + line.DefId + "' is not in item-tags.proposed.json");
                }
            }

            for (var i = 0; i < recipe.Tools.Count; i++)
            {
                if (!report.Tags.TagExists(recipe.Tools[i].Tag))
                {
                    AddUnknownTag(report, blocked,
                        recipe.Id + ": tool tag '" + recipe.Tools[i].Tag + "' is not carried by any proposed item");
                }
            }

            for (var i = 0; i < recipe.Outputs.Count; i++)
            {
                if (!report.Tags.TryGet(recipe.Outputs[i].DefId, out _))
                {
                    AddUnknownDef(report, blocked,
                        recipe.Id + ": output defId '" + recipe.Outputs[i].DefId + "' is not in item-tags.proposed.json");
                }
            }

            for (var i = 0; i < recipe.RepairOf.Count; i++)
            {
                if (!report.Tags.TagExists(recipe.RepairOf[i]))
                {
                    AddUnknownTag(report, blocked,
                        recipe.Id + ": repairOf tag '" + recipe.RepairOf[i] + "' is not carried by any proposed item");
                }
            }

            CheckDiscovery(report, recipe);
            CheckCookSkill(report, recipe);
            CheckStationTier(report, recipe);
        }

        private static void CheckCookSkill(ValidateReport report, RecipeDef recipe)
        {
            if (StationTypes.IsCookStation(recipe.Station.TypeId) &&
                !string.Equals(recipe.SkillKey, "cooking", StringComparison.Ordinal))
            {
                report.CookSkillWarnings.Add(recipe.Id + ": cook station '" + recipe.Station.TypeId
                    + "' has skillKey '" + (recipe.SkillKey ?? "") + "' (expected 'cooking')");
            }
        }

        private static void CheckStationTier(ValidateReport report, RecipeDef recipe)
        {
            var maxTier = StationTypes.MaxTier(recipe.Station.TypeId);
            if (recipe.Station.MinTier > maxTier)
            {
                report.StationTooHigh.Add(recipe.Id + ": station '" + recipe.Station.TypeId + "' minTier "
                    + recipe.Station.MinTier + " > StationTypes.MaxTier=" + maxTier);
            }
        }

        private static void AddUnknownDef(ValidateReport report, bool blocked, string message)
        {
            if (blocked)
            {
                report.BlockedUnknownDefIds.Add(message);
            }
            else
            {
                report.UnknownDefIds.Add(message);
            }
        }

        private static void AddUnknownTag(ValidateReport report, bool blocked, string message)
        {
            if (blocked)
            {
                report.BlockedUnknownTags.Add(message);
            }
            else
            {
                report.UnknownTags.Add(message);
            }
        }

        private static void CheckDiscovery(ValidateReport report, RecipeDef recipe)
        {
            if (recipe.Discovery.Kind == DiscoveryKind.Book)
            {
                ItemTagInfo book;
                if (!report.Tags.TryGet(recipe.Discovery.Arg, out book) || !report.Tags.HasBookTag(book.DefId))
                {
                    report.NoDiscovery.Add(recipe.Id + ": Book:" + recipe.Discovery.Arg
                        + " is not a proposed item carrying tag 'book_recipe'");
                }
            }
            else if (recipe.Discovery.Kind == DiscoveryKind.Teach && string.IsNullOrEmpty(recipe.Discovery.Arg))
            {
                report.NoDiscovery.Add(recipe.Id + ": Teach discovery has no npc role");
            }

            if (recipe.Discovery.Kind == DiscoveryKind.Level && recipe.MinLevel == 0)
            {
                report.LevelZero.Add(recipe.Id + ": discovery Level but minLevel is 0");
            }
        }

        private static void CheckSalvage(ValidateReport report)
        {
            if (report.Tags.Status.IndexOf("proposed", StringComparison.OrdinalIgnoreCase) < 0 ||
                report.Tags.Status.IndexOf("Inventory Storage", StringComparison.OrdinalIgnoreCase) < 0)
            {
                report.SalvageIssues.Add("item-tags.proposed.json: status must mark the defs as proposed by Inventory Storage");
            }

            for (var i = 0; i < report.Salvage.ByDefId.Count; i++)
            {
                var entry = report.Salvage.ByDefId[i];
                CheckSalvageEntry(report, entry, "byDefId");
                if (!report.Tags.TryGet(entry.Key, out _))
                {
                    report.UnknownDefIds.Add("salvage.json: byDefId key '" + entry.Key + "' is not in item-tags.proposed.json");
                }
            }

            for (var i = 0; i < report.Salvage.ByTag.Count; i++)
            {
                CheckSalvageEntry(report, report.Salvage.ByTag[i], "byTag");
                if (!report.Tags.TagExists(report.Salvage.ByTag[i].Key))
                {
                    report.UnknownTags.Add("salvage.json: byTag key '" + report.Salvage.ByTag[i].Key + "' is not carried by any proposed item");
                }
            }

            for (var i = 0; i < report.Salvage.ByRole.Count; i++)
            {
                CheckRoleEntry(report, report.Salvage.ByRole[i]);
            }

            for (var i = 0; i < RequiredRoles.Length; i++)
            {
                if (!ContainsRole(report.Salvage.ByRole, RequiredRoles[i]))
                {
                    report.SalvageIssues.Add("salvage.json: missing prop role '" + RequiredRoles[i] + "'");
                }
            }

            for (var i = 0; i < RequiredSalvageTags.Length; i++)
            {
                if (!ContainsTag(report.Salvage.ByTag, RequiredSalvageTags[i]))
                {
                    report.SalvageIssues.Add("salvage.json: missing byTag entry '" + RequiredSalvageTags[i] + "'");
                }
            }

            for (var i = 0; i < report.Salvage.ByDefId.Count; i++)
            {
                CheckSalvageLines(report, report.Salvage.ByDefId[i], "byDefId");
            }

            for (var i = 0; i < report.Salvage.ByTag.Count; i++)
            {
                CheckSalvageLines(report, report.Salvage.ByTag[i], "byTag");
            }

            for (var i = 0; i < report.Salvage.ByRole.Count; i++)
            {
                CheckSalvageLines(report, report.Salvage.ByRole[i], "byRole");
            }
        }

        private static void CheckSalvageEntry(ValidateReport report, SalvageEntry entry, string section)
        {
            if (entry.Lines.Count == 0)
            {
                report.SalvageIssues.Add("salvage.json: " + section + " '" + entry.Key + "' has no lines");
            }
        }

        private static void CheckSalvageLines(ValidateReport report, SalvageEntry entry, string section)
        {
            for (var i = 0; i < entry.Lines.Count; i++)
            {
                if (!report.Tags.TryGet(entry.Lines[i].DefId, out _))
                {
                    report.UnknownDefIds.Add("salvage.json: " + section + " '" + entry.Key + "' yields unknown defId '"
                        + entry.Lines[i].DefId + "'");
                }
            }
        }

        private static void CheckRoleEntry(ValidateReport report, SalvageEntry entry)
        {
            CheckSalvageEntry(report, entry, "byRole");
            if (entry.WorkMinutes < (int)SalvageRules.PropWorkMinutesMin || entry.WorkMinutes > (int)SalvageRules.PropWorkMinutesMax)
            {
                report.SalvageIssues.Add("salvage.json: role '" + entry.Key + "' workMinutes " + entry.WorkMinutes + " outside 20-90");
            }

            if (entry.NoiseRadius < SalvageRules.PropNoiseRadiusMin || entry.NoiseRadius > SalvageRules.PropNoiseRadiusMax)
            {
                report.SalvageIssues.Add("salvage.json: role '" + entry.Key + "' noiseRadius " + entry.NoiseRadius + " outside 12-25");
            }

            if (entry.Tools.Count == 0)
            {
                report.SalvageIssues.Add("salvage.json: role '" + entry.Key + "' has no tool tag");
            }

            for (var i = 0; i < entry.Tools.Count; i++)
            {
                if (!SalvageRules.IsPropSalvageTool(entry.Tools[i]))
                {
                    report.SalvageIssues.Add("salvage.json: role '" + entry.Key + "' tool '" + entry.Tools[i]
                        + "' is not tool_hammer/tool_break");
                }

                if (!report.Tags.TagExists(entry.Tools[i]))
                {
                    report.UnknownTags.Add("salvage.json: role '" + entry.Key + "' tool tag '" + entry.Tools[i]
                        + "' is not carried by any proposed item");
                }
            }
        }

        private static void CheckDuplicateIds(ValidateReport report)
        {
            var seen = new Dictionary<string, string>(StringComparer.Ordinal);
            for (var pass = 0; pass < 2; pass++)
            {
                var file = pass == 0 ? "recipes.json" : "recipes.blocked.json";
                var catalog = pass == 0 ? report.Recipes.Active : report.Recipes.Blocked;
                for (var i = 0; i < catalog.All.Count; i++)
                {
                    var recipe = catalog.All[i];
                    string previous;
                    if (seen.TryGetValue(recipe.Id, out previous))
                    {
                        report.DuplicateIds.Add("recipe id '" + recipe.Id + "' in " + file + " also in " + previous);
                    }
                    else
                    {
                        seen[recipe.Id] = file;
                    }
                }
            }
        }

        private static bool ContainsRole(List<SalvageEntry> entries, string role)
        {
            for (var i = 0; i < entries.Count; i++)
            {
                if (string.Equals(entries[i].Key, role, StringComparison.Ordinal))
                {
                    return true;
                }
            }

            return false;
        }

        private static bool ContainsTag(List<SalvageEntry> entries, string tag)
        {
            for (var i = 0; i < entries.Count; i++)
            {
                if (string.Equals(entries[i].Key, tag, StringComparison.Ordinal))
                {
                    return true;
                }
            }

            return false;
        }

        private static void WriteReport(ValidateReport report)
        {
            var lines = new List<string>
            {
                "Zombera crafting catalog validation",
                "root: " + LabPaths.RepoRoot,
                "recipes.json: " + report.Recipes.Active.Count + " recipes, " + report.Recipes.ActiveErrors.Count + " parse errors",
                "recipes.blocked.json: " + report.Recipes.Blocked.Count + " recipes, " + report.Recipes.BlockedErrors.Count + " parse errors",
                "item-tags.proposed.json: " + report.Tags.Count + " items, " + report.Tags.TagCount + " tags",
                "  status: " + report.Tags.Status,
                "salvage.json: " + report.Salvage.ByDefId.Count + " byDefId / " + report.Salvage.ByTag.Count
                    + " byTag / " + report.Salvage.ByRole.Count + " byRole entries",
                "station scan: " + report.Stations.Matches.Count + " matched, " + report.Stations.NearMisses.Count
                    + " rejected, " + report.Stations.PrefabCount + " prefabs",
                ""
            };

            AppendSection(lines, "parse errors", report.ParseErrors);
            AppendSection(lines, "unknown defIds", report.UnknownDefIds);
            AppendSection(lines, "unknown tags", report.UnknownTags);
            AppendWarningSection(lines, "cook-station recipes without skillKey cooking (warning)", report.CookSkillWarnings);
            AppendWarningSection(lines, "blocked rows that would reject once unblocked: defIds", report.BlockedUnknownDefIds);
            AppendWarningSection(lines, "blocked rows that would reject once unblocked: tags", report.BlockedUnknownTags);
            AppendSection(lines, "recipes with no discovery path", report.NoDiscovery);
            AppendSection(lines, "Level-discovery recipes with minLevel 0", report.LevelZero);
            AppendSection(lines, "station tiers above StationTypes.MaxTier", report.StationTooHigh);
            AppendSection(lines, "duplicate recipe ids across shipped files", report.DuplicateIds);
            AppendSection(lines, "salvage tables", report.SalvageIssues);

            lines.Add("");
            lines.Add("RESULT: " + (report.Pass ? "PASS" : "FAIL")
                + " (recipes=" + report.Recipes.Active.Count + ", blocked=" + report.Recipes.Blocked.Count
                + ", parseErrors=" + report.ParseErrors.Count + ")");
            Report.WriteText("validate.txt", lines);
        }

        private static void AppendSection(List<string> lines, string title, List<string> entries)
        {
            lines.Add("[" + title + "] " + entries.Count + " " + (entries.Count == 0 ? "PASS" : "FAIL"));
            for (var i = 0; i < entries.Count; i++)
            {
                lines.Add("  - " + entries[i]);
            }
        }

        /// <summary>Listed for the lab reader, but never part of the pass/fail result.</summary>
        private static void AppendWarningSection(List<string> lines, string title, List<string> entries)
        {
            lines.Add("[" + title + "] " + entries.Count + " " + (entries.Count == 0 ? "PASS" : "WARN"));
            for (var i = 0; i < entries.Count; i++)
            {
                lines.Add("  - " + entries[i]);
            }
        }
    }
}
