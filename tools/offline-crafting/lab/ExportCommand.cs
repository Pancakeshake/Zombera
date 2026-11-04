// `export`: RecipeCatalog.ToExportJson() of the SHIPPED active catalog for Money Trade's E1 check.
using System;
using System.IO;
using System.Text;
using Zombera.Crafting;

namespace Zombera.OfflineCrafting.Lab
{
    public static class ExportCommand
    {
        public static CommandResult Run()
        {
            var files = RecipeFiles.Load();
            var json = files.Active.ToExportJson();
            var path = LabPaths.Output("recipes-export.json");
            File.WriteAllText(path, json + Environment.NewLine, Encoding.UTF8);
            var pass = files.Active.Count > 0 && json.Length > 2 && files.ActiveErrors.Count == 0;
            var summary = "export " + (pass ? "PASS" : "FAIL")
                + " recipes=" + files.Active.Count
                + " bytes=" + json.Length
                + " file=recipes-export.json";
            return CommandResult.Create("export", pass, summary);
        }
    }
}
