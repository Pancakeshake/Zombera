// ApplyMeleeAssets.cs - P4 asset apply for the melee slot. Run:
//   unity command run_script --project-path A:/Zombera --file AgentScripts/melee/ApplyMeleeAssets.cs --entry ApplyMeleeAssets.Run
//
// (a) backs up Player_Default.controller and Resources/CombatSwingCatalog.asset under
//     A:\Zombera\artifacts\melee\backup\ before touching either;
// (b) adds Attack_Sword_HeavyD (UAL_Converted/Sword_Heavy_D.anim) to the main layer exactly as
//     Attack_Sword_HeavyA is wired: one state in the same state machine and three exit transitions
//     (IsInCombat + Speed<0.1 -> CombatIdle, IsInCombat + Speed>0.1 -> CombatLocomotion, !IsInCombat -> Idle,
//     each 0.15 s / exit 0.85 / hasExitTime). HeavyA has no entry/AnyState transition, so D has none either;
//     CombatSwingCatalog drives it by state name at runtime.
// (c) creates the five <Name>_MeleeWeaponData assets from MeleeWeaponDefaults and links
//     WeaponData.meleeWeaponData;
// (d) refreshes Resources/CombatSwingCatalog.asset from CombatSwingCatalog.CreateDefaultRows();
// (e) saves ONLY those assets, never a scene. The second run reports no changes.
using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using UnityEditor;
using UnityEditor.Animations;
using UnityEngine;
using Zombera.Combat;
using Zombera.Combat.Melee;
using Zombera.Data;

public static class ApplyMeleeAssets
{
    private const string ControllerPath = "Assets/02_Shared/Animations/Players/Player_Default.controller";
    private const string HeavyDClipPath = "Assets/02_Shared/Animations/UAL_Converted/Sword_Heavy_D.anim";
    private const string CatalogPath = "Assets/01_Game/05_Combat/Resources/CombatSwingCatalog.asset";
    private const string BackupDir = @"A:\Zombera\artifacts\melee\backup";
    private const string NewStateName = "Attack_Sword_HeavyD";

    [Serializable]
    private sealed class Report
    {
        public string controllerBackup;
        public string catalogBackup;
        public bool stateCreated;
        public int transitionsCreated;
        public int meleeAssetsCreated;
        public int meleeAssetsUpdated;
        public int weaponLinksSet;
        public bool catalogRefreshed;
        public bool catalogCreated;
        public bool saved;
        public List<string> errors = new List<string>();
    }

    public static string Run()
    {
        var report = new Report();
        try
        {
            Backup(report);
            ApplyController(report);
            ApplyWeaponData(report);
            RefreshCatalog(report);

            if (report.errors.Count == 0)
            {
                foreach (var asset in DirtyAssets)
                    if (asset != null) AssetDatabase.SaveAssetIfDirty(asset);
                report.saved = true;
            }
        }
        catch (Exception exception)
        {
            report.errors.Add(exception.GetType().Name + ": " + exception.Message);
        }

        var text = ToJson(report);
        var outDir = Path.Combine(ProjectRoot(), "artifacts", "melee");
        Directory.CreateDirectory(outDir);
        File.WriteAllText(Path.Combine(outDir, "p4-apply.json"), text, new UTF8Encoding(false));

        return "ApplyMeleeAssets " + (report.errors.Count == 0 ? "OK" : "FAIL") +
               " stateCreated=" + report.stateCreated +
               " transitionsCreated=" + report.transitionsCreated +
               " assetsCreated=" + report.meleeAssetsCreated +
               " assetsUpdated=" + report.meleeAssetsUpdated +
               " linksSet=" + report.weaponLinksSet +
               " catalogRefreshed=" + report.catalogRefreshed +
               " errors=" + report.errors.Count +
               (report.errors.Count > 0 ? " first=" + report.errors[0] : string.Empty);
    }

    private static readonly List<UnityEngine.Object> DirtyAssets = new List<UnityEngine.Object>(16);

    private static void Backup(Report report)
    {
        Directory.CreateDirectory(BackupDir);
        report.controllerBackup = BackupFile(ControllerPath, "Player_Default.controller");
        report.catalogBackup = BackupFile(CatalogPath, "CombatSwingCatalog.asset");
        // Rollback also restores the link fields on these five tracked assets.
        foreach (var row in MeleeWeaponDefaults.All)
            BackupFile(row.WeaponDataPath, Path.GetFileName(row.WeaponDataPath));
    }

    private static string BackupFile(string assetPath, string fileName)
    {
        var destination = Path.Combine(BackupDir, fileName);
        if (File.Exists(destination)) return destination + " (kept)";
        var source = Path.Combine(ProjectRoot(), assetPath.Replace('/', '\\'));
        if (!File.Exists(source)) return "<source missing: " + assetPath + ">";
        File.Copy(source, destination, false);
        return destination;
    }

    private static void ApplyController(Report report)
    {
        var controller = AssetDatabase.LoadAssetAtPath<AnimatorController>(ControllerPath);
        if (controller == null) { report.errors.Add("controller not found: " + ControllerPath); return; }
        var clip = AssetDatabase.LoadAssetAtPath<AnimationClip>(HeavyDClipPath);
        if (clip == null) { report.errors.Add("clip not found: " + HeavyDClipPath); return; }
        if (controller.layers == null || controller.layers.Length == 0) { report.errors.Add("controller has no layers"); return; }

        var machine = controller.layers[0].stateMachine;
        var combatIdle = FindState(machine, "CombatIdle");
        var combatLocomotion = FindState(machine, "CombatLocomotion");
        var idle = FindState(machine, "Idle");
        if (combatIdle == null || combatLocomotion == null || idle == null)
        {
            report.errors.Add("missing destination state(s): CombatIdle=" + (combatIdle != null) +
                              " CombatLocomotion=" + (combatLocomotion != null) + " Idle=" + (idle != null));
            return;
        }

        var state = FindState(machine, NewStateName);
        if (state == null)
        {
            state = machine.AddState(NewStateName, new Vector3(1565f, 2600f, 0f));
            report.stateCreated = true;
        }
        if (state.motion != clip) state.motion = clip;
        if (state.writeDefaultValues) state.writeDefaultValues = false;
        if (!Mathf.Approximately(state.speed, 1f)) state.speed = 1f;
        EditorUtility.SetDirty(controller);
        EditorUtility.SetDirty(machine);
        DirtyAssets.Add(controller);

        report.transitionsCreated += EnsureTransition(state, combatIdle, AnimatorConditionMode.If, 0.1f, false);
        report.transitionsCreated += EnsureTransition(state, combatLocomotion, AnimatorConditionMode.If, 0.1f, true);
        report.transitionsCreated += EnsureTransition(state, idle, AnimatorConditionMode.IfNot, 0.1f, false);
        EditorUtility.SetDirty(state);
    }

    private static AnimatorState FindState(AnimatorStateMachine machine, string name)
    {
        foreach (var child in machine.states)
            if (child.state != null && string.Equals(child.state.name, name, StringComparison.Ordinal))
                return child.state;
        return null;
    }

    private static int EnsureTransition(AnimatorState state, AnimatorState destination,
        AnimatorConditionMode combatMode, float speedThreshold, bool hasSpeed)
    {
        var wantedConditions = hasSpeed ? 2 : 1;
        foreach (var existing in state.transitions)
        {
            if (existing.destinationState != destination) continue;
            if (existing.conditions != null && existing.conditions.Length == wantedConditions) return 0;
        }

        var transition = state.AddTransition(destination);
        transition.hasExitTime = true;
        transition.exitTime = 0.85f;
        transition.duration = 0.15f;
        transition.hasFixedDuration = true;
        transition.orderedInterruption = true;
        transition.canTransitionToSelf = true;
        transition.AddCondition(combatMode, 0f, "IsInCombat");
        if (hasSpeed) transition.AddCondition(AnimatorConditionMode.Greater, speedThreshold, "Speed");
        else if (combatMode == AnimatorConditionMode.If) transition.AddCondition(AnimatorConditionMode.Less, speedThreshold, "Speed");
        return 1;
    }

    private static void ApplyWeaponData(Report report)
    {
        foreach (var row in MeleeWeaponDefaults.All)
        {
            var assetPath = row.WeaponDataPath.Replace("_WeaponData.asset", "_MeleeWeaponData.asset");
            var asset = AssetDatabase.LoadAssetAtPath<MeleeWeaponData>(assetPath);
            if (asset == null)
            {
                asset = ScriptableObject.CreateInstance<MeleeWeaponData>();
                asset.name = Path.GetFileNameWithoutExtension(assetPath);
                AssetDatabase.CreateAsset(asset, assetPath);
                report.meleeAssetsCreated++;
                ApplyRow(asset, row);
                EditorUtility.SetDirty(asset);
            }
            else if (ApplyRow(asset, row))
            {
                report.meleeAssetsUpdated++;
                EditorUtility.SetDirty(asset);
            }
            DirtyAssets.Add(asset);

            var weaponData = AssetDatabase.LoadAssetAtPath<WeaponData>(row.WeaponDataPath);
            if (weaponData == null) { report.errors.Add("WeaponData not found: " + row.WeaponDataPath); continue; }
            if (weaponData.meleeWeaponData == asset) continue;
            weaponData.meleeWeaponData = asset;
            report.weaponLinksSet++;
            EditorUtility.SetDirty(weaponData);
            DirtyAssets.Add(weaponData);
        }
    }

    private static bool ApplyRow(MeleeWeaponData asset, MeleeWeaponDefault row)
    {
        var changed = false;
        if (asset.meleeClass != row.Class) { asset.meleeClass = row.Class; changed = true; }
        if (asset.twoHanded != row.TwoHanded) { asset.twoHanded = row.TwoHanded; changed = true; }
        if (asset.requiredStrength != row.RequiredStrength) { asset.requiredStrength = row.RequiredStrength; changed = true; }
        if (!Mathf.Approximately(asset.weightKg, row.WeightKg)) { asset.weightKg = row.WeightKg; changed = true; }
        if (!Mathf.Approximately(asset.reachMeters, row.ReachMeters)) { asset.reachMeters = row.ReachMeters; changed = true; }
        var light = (CombatAttackStyle)row.LightStyle;
        if (asset.lightStyle != light) { asset.lightStyle = light; changed = true; }
        var heavy = (CombatAttackStyle)row.HeavyStyle;
        if (asset.heavyStyle != heavy) { asset.heavyStyle = heavy; changed = true; }
        if (asset.takedown != row.Takedown) { asset.takedown = row.Takedown; changed = true; }
        if (asset.holdStyle != row.HoldStyle) { asset.holdStyle = row.HoldStyle; changed = true; }
        return changed;
    }

    private static void RefreshCatalog(Report report)
    {
        var catalog = AssetDatabase.LoadAssetAtPath<CombatSwingCatalogAsset>(CatalogPath);
        if (catalog == null)
        {
            catalog = ScriptableObject.CreateInstance<CombatSwingCatalogAsset>();
            catalog.name = "CombatSwingCatalog";
            AssetDatabase.CreateAsset(catalog, CatalogPath);
            report.catalogCreated = true;
        }
        catalog.Initialize(CombatSwingCatalog.CreateDefaultRows(), CombatSwingCatalog.ZombieAltAttackChance);
        EditorUtility.SetDirty(catalog);
        report.catalogRefreshed = true;
        DirtyAssets.Add(catalog);
    }

    private static string ToJson(Report report)
    {
        var json = new StringBuilder();
        json.AppendLine("{");
        json.AppendLine("  \"generatedUtc\": \"" + DateTime.UtcNow.ToString("o") + "\",");
        json.AppendLine("  \"controllerPath\": \"" + ControllerPath + "\",");
        json.AppendLine("  \"controllerBackup\": \"" + Escape(report.controllerBackup) + "\",");
        json.AppendLine("  \"catalogBackup\": \"" + Escape(report.catalogBackup) + "\",");
        json.AppendLine("  \"stateCreated\": " + Bool(report.stateCreated) + ",");
        json.AppendLine("  \"transitionsCreated\": " + report.transitionsCreated + ",");
        json.AppendLine("  \"meleeAssetsCreated\": " + report.meleeAssetsCreated + ",");
        json.AppendLine("  \"meleeAssetsUpdated\": " + report.meleeAssetsUpdated + ",");
        json.AppendLine("  \"weaponLinksSet\": " + report.weaponLinksSet + ",");
        json.AppendLine("  \"catalogCreated\": " + Bool(report.catalogCreated) + ",");
        json.AppendLine("  \"catalogRefreshed\": " + Bool(report.catalogRefreshed) + ",");
        json.AppendLine("  \"saved\": " + Bool(report.saved) + ",");
        json.Append("  \"errors\": [");
        for (var index = 0; index < report.errors.Count; index++)
            json.Append((index > 0 ? ", " : string.Empty) + "\"" + Escape(report.errors[index]) + "\"");
        json.AppendLine("]");
        json.AppendLine("}");
        return json.ToString();
    }

    private static string Bool(bool value) { return value ? "true" : "false"; }

    private static string Escape(string value)
    {
        return (value ?? string.Empty).Replace("\\", "\\\\").Replace("\"", "\\\"");
    }

    private static string ProjectRoot()
    {
        return Path.GetFullPath(Path.Combine(Application.dataPath, ".."));
    }
}
