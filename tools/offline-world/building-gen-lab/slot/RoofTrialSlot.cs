#if UNITY_EDITOR
// RoofTrialSlot.cs - building-gen-lab roof slot: prove the pitched-roof patch on eight throwaway houses.
// Entries: Check (read-only), DryRun (read-only), DirtyBefore, Generate, Cleanup, DirtyAfter. One run_script
// call is one observation; statics reset between calls, so every entry stands alone. The generator's private
// settings factory, output-folder resolver, freshness flag and internal validator are reached by reflection
// because run_script compiles this file as its own assembly. Houses live only under Assets/ZZ_RoofTrialScratch;
// Render() is its own run_script file (RoofTrialRender.cs) so each file compiles on its own.
using System;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using System.Text;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using Zombera.Editor;
using Zombera.World.City;
public static class RoofTrialSlot
{
    private const string Scratch = "Assets/ZZ_RoofTrialScratch";
    private const string OutDir = "A:/Zombera/artifacts/building-gen-lab/roof-slot";
    private const int MaxHouses = 8, ShownForeign = 40;
    // Frozen dirt left in the editor's memory by other work: reported, never a reason to stop.
    private static readonly string[] KnownForeign =
    {
        "Drawer27.fbx", "AssetIndexer.asset", "Horse_Placeholder.fbx",
    };
    private const string RoofTypesFolder = "Assets/02_Shared/ScriptableObjects/Buildings/RoofTypes";
    private const string TemplatesFolder = "Assets/02_Shared/ScriptableObjects/Buildings/Templates/Residential";
    private const BindingFlags StaticAny = BindingFlags.NonPublic | BindingFlags.Public | BindingFlags.Static;
    private sealed class House
    {
        public string Label, Template, Config;
        public int W, D, Floors;
    }
    private sealed class Outcome
    {
        public string Line;
        public string Stop;
    }
    private static readonly House[] Houses =
    {
        new House { Label = "Gable_5x4", Template = "Residential_1BR", Config = "GableRoof_Default", W = 5, D = 4, Floors = 1 },
        new House { Label = "LowPitch_6x6", Template = "Residential_1BR", Config = "LowPitchGable", W = 6, D = 6, Floors = 1 },
        new House { Label = "Steep_4x4", Template = "Residential_1BR", Config = "SteepGable", W = 4, D = 4, Floors = 1 },
        new House { Label = "Saltbox_5x4", Template = "Residential_1BR", Config = "SaltboxRoof_Default", W = 5, D = 4, Floors = 1 },
        new House { Label = "Gambrel_6x4", Template = "Residential_1BR", Config = "GambrelRoof_Default", W = 6, D = 4, Floors = 1 },
        new House { Label = "Shed_4x4", Template = "Residential_1BR", Config = "ShedRoof_Default", W = 4, D = 4, Floors = 1 },
        new House { Label = "Shed2F_4x4", Template = "TwoStoryHouse", Config = "ShedRoof_Default", W = 4, D = 4, Floors = 2 },
        new House { Label = "Flat_5x4", Template = "Residential_1BR", Config = "FlatRoof_Default", W = 5, D = 4, Floors = 1 },
    };
    // ── Entry points ────────────────────────────────────────────────
    public static string Check()
    {
        try
        {
            var patch = PatchField() != null && PeakMethod() != null;
            var configs = new List<string>();
            var templates = new List<string>();
            var missing = new List<string>();
            var roofOk = 0;
            var templateOk = 0;
            foreach (var house in Houses)
            {
                if (!configs.Contains(house.Config))
                {
                    configs.Add(house.Config);
                    if (LoadRoofConfig(house.Config) != null) roofOk++;
                    else missing.Add("roof:" + house.Config);
                }
                if (templates.Contains(house.Template)) continue;
                templates.Add(house.Template);
                if (LoadTemplate(house.Template) != null) templateOk++;
                else missing.Add("template:" + house.Template);
            }
            var text = "patch=" + (patch ? "applied" : "absent")
                       + " scratchExists=" + ScratchExists()
                       + " roofConfigs=" + roofOk + "/" + configs.Count
                       + " templates=" + templateOk + "/" + templates.Count
                       + " missing=" + (missing.Count == 0 ? "none" : string.Join(",", missing));
            return Write("check", text);
        }
        catch (Exception e) { return Fail("check", e); }
    }
    public static string DryRun()
    {
        try
        {
            var refusal = GenerateRefusal();
            if (refusal != null) return "REFUSED: " + refusal;
            var settings = CreateSettings();
            if (settings == null) return "REFUSED: CreateRegenerationSettings not found";
            var suppress = SuppressField();
            if (suppress == null) return "REFUSED: s_SuppressPostGenerateFreshness not found";
            var clones = new List<UnityEngine.Object>();
            var suppressed = false;
            string resolved;
            string validator;
            bool restored;
            try
            {
                if (!PrepareOutput(settings, clones, out var folderError))
                    return "REFUSED: " + folderError;
                ApplySettings(settings);
                resolved = ResolveOutput(settings);
                validator = PrepareHouse(settings, Houses[0], clones, out var houseError)
                    ? null : "first house: " + houseError;
                suppress.SetValue(null, true);
                suppressed = (bool)suppress.GetValue(null);
                if (!suppressed)
                {
                    suppress.SetValue(null, false);
                    return "REFUSED: freshness suppression did not stick";
                }
                if (validator == null) validator = Validate(settings) ?? "ok";
            }
            finally
            {
                suppress.SetValue(null, false);
                restored = (bool)suppress.GetValue(null);
                DestroyAll(clones);
            }
            var text = "freshness suppressed=" + Bool(suppressed) + " restored=" + Bool(restored)
                       + " resolvedOutput=" + resolved + " validator=" + validator
                       + " patch=" + (PatchField() != null && PeakMethod() != null ? "applied" : "absent")
                       + " generateCalled=false";
            return Write("dryrun", text);
        }
        catch (Exception e) { return Fail("dryrun", e); }
    }
    public static string DirtyBefore()
    {
        try
        {
            var paths = Collect();
            var scenes = DirtyScenes();
            Directory.CreateDirectory(OutDir);
            var lines = new List<string>(paths) { "#scenes " + scenes };
            File.WriteAllLines(Path.Combine(OutDir, "dirty-before.txt"), lines);
            var known = new List<string>();
            var unknown = new List<string>();
            SplitForeign(paths, known, unknown);
            var stop = unknown.Count > 0 || !string.Equals(scenes, "none", StringComparison.Ordinal);
            var text = "dirtyPaths=" + paths.Count + " knownForeign=" + known.Count
                       + " unknownForeign=" + unknown.Count + " scenesDirty=" + scenes
                       + " STOP=" + (stop ? "yes" : "no") + ForeignSummary(known, unknown);
            Write("dirtybefore", text);
            return text;
        }
        catch (Exception e) { return Fail("dirtybefore", e); }
    }
    public static string Generate()
    {
        try
        {
            var refusal = GenerateRefusal();
            if (refusal != null) return "REFUSED: " + refusal;
            var settings = CreateSettings();
            if (settings == null) return "REFUSED: CreateRegenerationSettings not found";
            var suppress = SuppressField();
            if (suppress == null) return "REFUSED: s_SuppressPostGenerateFreshness not found";
            var clones = new List<UnityEngine.Object>();
            try
            {
                if (!PrepareOutput(settings, clones, out var folderError))
                    return "REFUSED: " + folderError;
                ApplySettings(settings);
                suppress.SetValue(null, true);
                if (!(bool)suppress.GetValue(null))
                {
                    suppress.SetValue(null, false);
                    return "REFUSED: freshness suppression did not stick";
                }
                string stop;
                List<string> lines;
                try { stop = RunHouses(settings, clones, out lines); }
                finally { suppress.SetValue(null, false); }
                Directory.CreateDirectory(OutDir);
                File.WriteAllLines(Path.Combine(OutDir, "houses.txt"), lines);
                var ok = lines.FindAll(line => line.Split('|')[1].StartsWith(Scratch + "/", StringComparison.Ordinal)).Count;
                var text = "freshness suppressed=true houses=" + lines.Count + " ok=" + ok
                           + (stop == null ? string.Empty : " " + stop)
                           + " -> houses.txt";
                return Write("generate", text);
            }
            finally { DestroyAll(clones); }
        }
        catch (Exception e) { return Fail("generate", e); }
    }
    public static string Cleanup()
    {
        try
        {
            var existed = ScratchExists();
            if (existed) AssetDatabase.DeleteAsset(Scratch);
            var valid = AssetDatabase.IsValidFolder(Scratch);
            var folder = Directory.Exists(ScratchAbsolute());
            var meta = File.Exists(ScratchAbsolute() + ".meta");
            var pass = !valid && !folder && !meta;
            var text = "existed=" + existed + " validFolder=" + valid
                       + " dirExists=" + folder + " metaExists=" + meta
                       + " cleanup=" + (pass ? "PASS" : "FAIL");
            return Write("cleanup", text);
        }
        catch (Exception e) { return Fail("cleanup", e); }
    }
    public static string DirtyAfter()
    {
        try
        {
            var paths = Collect();
            var scenes = DirtyScenes();
            Directory.CreateDirectory(OutDir);
            var afterLines = new List<string>(paths) { "#scenes " + scenes };
            File.WriteAllLines(Path.Combine(OutDir, "dirty-after.txt"), afterLines);
            var beforePaths = new List<string>();
            var beforeScenes = "none";
            var beforePath = Path.Combine(OutDir, "dirty-before.txt");
            if (File.Exists(beforePath))
            {
                foreach (var line in File.ReadAllLines(beforePath))
                {
                    if (line.StartsWith("#scenes ", StringComparison.Ordinal))
                        beforeScenes = line.Substring("#scenes ".Length);
                    else if (!line.StartsWith("#", StringComparison.Ordinal))
                        beforePaths.Add(line);
                }
            }
            var added = paths.FindAll(path => !beforePaths.Contains(path));
            var scratch = added.FindAll(IsScratch);
            var known = new List<string>();
            var unknown = new List<string>();
            SplitForeign(added, known, unknown);
            var dirtyBefore = SceneNames(beforeScenes);
            var newDirt = SceneNames(scenes).FindAll(name => !dirtyBefore.Contains(name));
            var stop = unknown.Count > 0 || !string.Equals(scenes, "none", StringComparison.Ordinal);
            var text = "dirtyPaths=" + paths.Count + " new=" + added.Count + " underScratch=" + scratch.Count
                       + " knownForeign=" + known.Count + " unknownForeign=" + unknown.Count
                       + " scenesDirty=" + scenes
                       + " sceneDirtNew=" + (newDirt.Count == 0 ? "none" : string.Join(",", newDirt))
                       + " STOP=" + (stop ? "yes" : "no") + ForeignSummary(known, unknown);
            Write("dirtyafter", text);
            return text;
        }
        catch (Exception e) { return Fail("dirtyafter", e); }
    }
    // ── Generate helpers ────────────────────────────────────────────
    private static string GenerateRefusal()
    {
        if (PatchField() == null || PeakMethod() == null) return "patch absent";
        if (ScratchExists()) return "scratch folder already exists: " + Scratch;
        if (EditorApplication.isPlaying) return "EditorApplication.isPlaying";
        if (EditorApplication.isCompiling) return "EditorApplication.isCompiling";
        return null;
    }
    private static bool PrepareOutput(
        GeneratorSettings settings, List<UnityEngine.Object> clones, out string error)
    {
        error = null;
        if (settings.KitConfig != null)
        {
            var kit = UnityEngine.Object.Instantiate(settings.KitConfig);
            kit.hideFlags = HideFlags.DontSave;
            kit.outputFolder = Scratch;
            settings.KitConfig = kit;
            clones.Add(kit);
        }
        else
        {
            settings.OutputFolder = Scratch;
        }
        var resolved = ResolveOutput(settings);
        if (resolved == Scratch) return true;
        error = "ResolveOutputFolder returned '" + resolved + "', expected '" + Scratch + "'";
        return false;
    }
    private static void ApplySettings(GeneratorSettings settings)
    {
        settings.GenerateProxyPrefab = false;
        settings.SkipRoofAndCeiling = false;
        settings.UseManualGeneration = true;
        settings.BuildingCategoryOverride = CityDistrictType.Residential;
        settings.UseFixedRandomSeed = true;
        settings.RandomSeed = 1;
        settings.SelectedTemplateIndex = 0;
        settings.SkyscraperMode = false;
    }
    private static bool PrepareHouse(
        GeneratorSettings settings, House house, List<UnityEngine.Object> clones, out string error)
    {
        error = null;
        var template = LoadTemplate(house.Template);
        var config = LoadRoofConfig(house.Config);
        if (template == null || config == null) { error = "missing template or roof config"; return false; }
        if (settings.ArchetypeLibrary == null) { error = "no archetype library"; return false; }
        var clone = UnityEngine.Object.Instantiate(template);
        clone.hideFlags = HideFlags.DontSave;
        clone.AllowedRoofTypes = new[] { config };
        clones.Add(clone);
        var library = UnityEngine.Object.Instantiate(settings.ArchetypeLibrary);
        library.hideFlags = HideFlags.DontSave;
        library.ResidentialTemplates = new[] { clone };
        settings.ArchetypeLibrary = library;
        clones.Add(library);
        settings.FloorCount = house.Floors;
        settings.FixedWidthCells = house.W;
        settings.FixedDepthCells = house.D;
        return true;
    }
    private static string RunHouses(
        GeneratorSettings settings, List<UnityEngine.Object> clones, out List<string> lines)
    {
        lines = new List<string>();
        for (var i = 0; i < Houses.Length && i < MaxHouses; i++)
        {
            var outcome = GenerateOne(settings, Houses[i], clones);
            lines.Add(outcome.Line);
            if (outcome.Stop != null) return outcome.Stop;
        }
        return null;
    }
    private static Outcome GenerateOne(
        GeneratorSettings settings, House house, List<UnityEngine.Object> clones)
    {
        if (!PrepareHouse(settings, house, clones, out var error)) return Failed(house, error);
        var validator = Validate(settings);
        if (validator != null)
        {
            var failure = "FAILED validator: " + validator;
            return new Outcome { Line = Row(house, failure), Stop = failure };
        }
        var path = ModularSingleLevelHouseGeneratorTool.Generate(settings);
        if (path == null) return Failed(house, "Generate returned null");
        if (!path.StartsWith(Scratch + "/", StringComparison.Ordinal))
            return new Outcome { Line = Row(house, path), Stop = "VIOLATION path=" + path };
        return new Outcome { Line = Row(house, path) };
    }
    private static string Validate(GeneratorSettings settings)
    {
        var type = typeof(ModularSingleLevelHouseGeneratorTool).Assembly.GetType(
            "Zombera.Editor.GeneratorSettingsValidator", false);
        if (type == null) return "type missing";
        var method = type.GetMethod(
            "TryNormalizeForGeneration", BindingFlags.NonPublic | BindingFlags.Public | BindingFlags.Static);
        if (method == null) return "method missing";
        var args = new object[] { settings, null, null };
        var result = method.Invoke(null, args);
        if (result is bool passed && passed) return null;
        return args[2] as string ?? "unknown error";
    }
    private static Outcome Failed(House house, string reason)
    {
        Debug.LogWarning("[RoofTrialSlot] " + house.Label + " FAILED: " + reason);
        return new Outcome { Line = Row(house, "FAILED") };
    }
    private static string Row(House house, string path) =>
        house.Label + "|" + path + "|" + house.Config + "|" + house.W + "|" + house.D + "|" + house.Floors;
    // ── Asset loading, census and scene dirt ───────────────────────
    private static RoofTypeConfig LoadRoofConfig(string name)
    {
        var guids = AssetDatabase.FindAssets("t:RoofTypeConfig " + name, new[] { RoofTypesFolder });
        foreach (var guid in guids)
        {
            var path = AssetDatabase.GUIDToAssetPath(guid);
            if (!string.Equals(Path.GetFileNameWithoutExtension(path), name, StringComparison.Ordinal))
                continue;
            var config = AssetDatabase.LoadAssetAtPath<RoofTypeConfig>(path);
            if (config != null) return config;
        }
        return null;
    }
    private static ResidentialHouseTemplate LoadTemplate(string name) =>
        AssetDatabase.LoadAssetAtPath<ResidentialHouseTemplate>(TemplatesFolder + "/" + name + ".asset");
    private static List<string> Collect()
    {
        var all = Resources.FindObjectsOfTypeAll<UnityEngine.Object>();
        var paths = new SortedSet<string>(StringComparer.Ordinal);
        for (var i = 0; i < all.Length; i++)
        {
            var item = all[i];
            if (item == null || !EditorUtility.IsPersistent(item) || !EditorUtility.IsDirty(item)) continue;
            var path = AssetDatabase.GetAssetPath(item);
            if (path.StartsWith("Assets/", StringComparison.Ordinal)
                || path.StartsWith("Packages/", StringComparison.Ordinal)) paths.Add(path);
        }
        return new List<string>(paths);
    }
    private static string DirtyScenes()
    {
        var names = new List<string>();
        for (var i = 0; i < EditorSceneManager.loadedSceneCount; i++)
        {
            var scene = EditorSceneManager.GetSceneAt(i);
            if (scene.isLoaded && scene.isDirty) names.Add(scene.name);
        }
        return names.Count == 0 ? "none" : string.Join(",", names);
    }
    private static List<string> SceneNames(string csv) =>
        string.IsNullOrEmpty(csv) || csv == "none" ? new List<string>() : new List<string>(csv.Split(','));
    private static bool IsKnownForeign(string path)
    {
        var name = Path.GetFileName(path);
        foreach (var known in KnownForeign)
            if (string.Equals(known, name, StringComparison.OrdinalIgnoreCase)) return true;
        return false;
    }
    private static void SplitForeign(List<string> paths, List<string> known, List<string> unknown)
    {
        foreach (var path in paths)
        {
            if (IsScratch(path)) continue;
            if (!IsKnownForeign(path)) { unknown.Add(path); continue; }
            known.Add(Path.GetFileName(path));
        }
    }
    private static string ForeignSummary(List<string> known, List<string> unknown)
    {
        var text = string.Empty;
        if (known.Count > 0) text += "\nknownForeign " + string.Join(",", known);
        if (unknown.Count == 0) return text;
        var shown = unknown.GetRange(0, Math.Min(unknown.Count, ShownForeign));
        return text + "\n" + string.Join("\n", shown);
    }
    // ── Reflection and paths ────────────────────────────────────────
    private static FieldInfo PatchField() =>
        typeof(RoofTypeConfig).GetField("ReferencePitchDeg", BindingFlags.Public | BindingFlags.Instance);
    private static MethodInfo PeakMethod() =>
        typeof(ModularSingleLevelHouseGeneratorTool).GetMethod("PitchedPeakHeight", StaticAny);
    private static FieldInfo SuppressField() =>
        typeof(ModularSingleLevelHouseGeneratorTool).GetField(
            "s_SuppressPostGenerateFreshness", BindingFlags.NonPublic | BindingFlags.Static);
    private static GeneratorSettings CreateSettings()
    {
        var method = typeof(ModularSingleLevelHouseGeneratorTool).GetMethod(
            "CreateRegenerationSettings", BindingFlags.NonPublic | BindingFlags.Static);
        return method == null ? null : method.Invoke(null, new object[] { false }) as GeneratorSettings;
    }
    private static string ResolveOutput(GeneratorSettings settings)
    {
        var method = typeof(ModularSingleLevelHouseGeneratorTool).GetMethod(
            "ResolveOutputFolder", BindingFlags.NonPublic | BindingFlags.Static);
        return method == null ? null : method.Invoke(null, new object[] { settings }) as string;
    }
    private static bool ScratchExists() =>
        AssetDatabase.IsValidFolder(Scratch) || Directory.Exists(ScratchAbsolute());
    private static bool IsScratch(string path) =>
        string.Equals(path, Scratch, StringComparison.Ordinal)
        || path.StartsWith(Scratch + "/", StringComparison.Ordinal);
    private static string ScratchAbsolute() =>
        Path.Combine(Path.GetFullPath(Path.Combine(Application.dataPath, "..")), "Assets", "ZZ_RoofTrialScratch");
    private static void DestroyAll(List<UnityEngine.Object> clones)
    {
        for (var i = clones.Count - 1; i >= 0; i--)
            if (clones[i] != null) UnityEngine.Object.DestroyImmediate(clones[i]);
    }
    private static string Bool(bool value) => value ? "true" : "false";
    private static string Write(string entry, string text)
    {
        Directory.CreateDirectory(OutDir);
        File.WriteAllText(Path.Combine(OutDir, entry + ".txt"), text + "\n", new UTF8Encoding(false));
        return text;
    }
    private static string Fail(string entry, Exception e)
    {
        var message = "ERROR " + e.GetType().Name + ": "
                      + (e.Message ?? string.Empty).Replace('\r', ' ').Replace('\n', ' ');
        try { Write(entry, message); }
        catch (Exception) { }
        return message;
    }
}
#endif
