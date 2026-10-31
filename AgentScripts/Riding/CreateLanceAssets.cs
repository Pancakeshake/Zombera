// run_script entry: creates the R7 lance weapon assets from Model/Lance.fbx and registers the item.
//   unity command run_script --file AgentScripts/Riding/CreateLanceAssets.cs --entry CreateLanceAssets.DryRun
//   unity command run_script --file AgentScripts/Riding/CreateLanceAssets.cs --entry CreateLanceAssets.Run
//   unity command run_script --file AgentScripts/Riding/CreateLanceAssets.cs --entry CreateLanceAssets.Verify
// Nothing here calls AssetDatabase.SaveAssets; only the assets this script owns are saved with SaveAssetIfDirty.
using System;
using System.Collections.Generic;
using System.Text;
using UnityEditor;
using UnityEngine;
using Zombera.Combat;
using Zombera.Combat.Melee;
using Zombera.Data;
using Zombera.Inventory;

public static class CreateLanceAssets
{
    private const string Root = "Assets/01_Game/05_Combat/Weapons/Melee/Lance";
    private const string ModelFolder = Root + "/Model";
    private const string DataFolder = Root + "/Data";
    private const string FbxPath = ModelFolder + "/Lance.fbx";
    private const string PrefabPath = Root + "/Lance.prefab";
    private const string MeleePath = DataFolder + "/Lance_MeleeWeaponData.asset";
    private const string WeaponPath = DataFolder + "/Lance_WeaponData.asset";
    private const string ItemPath = Root + "/Lance.asset";
    private const string ItemId = "weapon_lance";
    private const string WeaponId = "weapon_lance_default";

    public static string DryRun()
    {
        var sb = new StringBuilder(512);
        sb.AppendLine("[DryRun] " + Root);
        sb.AppendLine("  fbx      : " + Exists(FbxPath) + " " + FbxPath);
        sb.AppendLine("  prefab   : " + Exists(PrefabPath) + " " + PrefabPath);
        sb.AppendLine("  melee    : " + Exists(MeleePath) + " " + MeleePath);
        sb.AppendLine("  weapon   : " + Exists(WeaponPath) + " " + WeaponPath);
        sb.AppendLine("  item     : " + Exists(ItemPath) + " " + ItemPath);
        sb.AppendLine("  registries:");
        AppendRegistries(sb, null, false);
        sb.AppendLine("  code rows: MeleeWeaponDefaults " + CodeRowState()
                      + "; CombatSwingCatalog has the Lance row in code.");
        sb.AppendLine("  no writes performed");
        return sb.ToString().TrimEnd();
    }

    public static string Run()
    {
        if (Application.isPlaying) return "[FAIL] leave play mode before creating assets";
        if (AssetDatabase.LoadAssetAtPath<GameObject>(FbxPath) == null)
            return "[FAIL] model missing: " + FbxPath;

        EnsureFolders();
        var prefab = EnsurePrefab();
        if (prefab == null) return "[FAIL] prefab could not be created at " + PrefabPath;

        var melee = EnsureMeleeData();
        var weapon = EnsureWeaponData(melee);
        var item = EnsureItem(prefab, weapon);
        LinkExisting(melee, weapon, item, prefab);
        Save(melee);
        Save(weapon);
        Save(item);

        var sb = new StringBuilder(512);
        sb.AppendLine("[Run] created/updated " + Root);
        sb.AppendLine("  prefab   : " + PrefabPath);
        sb.AppendLine("  melee    : " + MeleePath + " class=" + melee.meleeClass);
        sb.AppendLine("  weapon   : " + WeaponPath);
        sb.AppendLine("  item     : " + ItemPath + " id=" + ItemId);
        sb.AppendLine("  registries:");
        AppendRegistries(sb, item, true);
        sb.AppendLine("  code rows: MeleeWeaponDefaults " + CodeRowState()
                      + " (a run_script cannot append a code array; add the row at source).");
        sb.AppendLine("  SaveAssets was not called.");
        return sb.ToString().TrimEnd();
    }

    public static string Verify()
    {
        var melee = AssetDatabase.LoadAssetAtPath<MeleeWeaponData>(MeleePath);
        var weapon = AssetDatabase.LoadAssetAtPath<WeaponData>(WeaponPath);
        var item = AssetDatabase.LoadAssetAtPath<ItemDefinition>(ItemPath);
        var prefab = AssetDatabase.LoadAssetAtPath<GameObject>(PrefabPath);

        var sb = new StringBuilder(512);
        sb.AppendLine("[Verify] " + Root);
        var ok = true;
        ok &= Check(sb, "prefab", prefab != null);
        ok &= Check(sb, "prefab renderer", prefab != null && prefab.GetComponentInChildren<Renderer>() != null);
        ok &= Check(sb, "melee asset", melee != null);
        ok &= Check(sb, "melee class", melee != null && melee.meleeClass == MeleeClass.Lance);
        ok &= Check(sb, "melee light style", melee != null && melee.lightStyle == CombatAttackStyle.SwordLightB);
        ok &= Check(sb, "weapon asset", weapon != null && weapon.weaponCategory == WeaponCategory.Melee);
        ok &= Check(sb, "weapon links melee", weapon != null && ReferenceEquals(weapon.meleeWeaponData, melee));
        ok &= Check(sb, "item asset", item != null && item.itemId == ItemId);
        ok &= Check(sb, "item links weapon", item != null && ReferenceEquals(item.equippedWeaponData, weapon));
        ok &= Check(sb, "item links prefab", item != null && ReferenceEquals(item.equippedVisualPrefab, prefab));
        AppendRegistries(sb, item, false);
        ok &= Check(sb, "ItemSaveRegistry registration", IsRegistered(item));
        sb.AppendLine("  code rows: MeleeWeaponDefaults " + CodeRowState());
        sb.AppendLine("  result   : " + (ok ? "PASS" : "FAIL"));
        return sb.ToString().TrimEnd();
    }

    private static GameObject EnsurePrefab()
    {
        var existing = AssetDatabase.LoadAssetAtPath<GameObject>(PrefabPath);
        if (existing != null) return existing;

        var source = AssetDatabase.LoadAssetAtPath<GameObject>(FbxPath);
        if (source == null) return null;

        var instance = UnityEngine.Object.Instantiate(source);
        instance.name = "Lance";
        var prefab = PrefabUtility.SaveAsPrefabAsset(instance, PrefabPath);
        UnityEngine.Object.DestroyImmediate(instance);
        return prefab;
    }

    private static MeleeWeaponData EnsureMeleeData()
    {
        var data = AssetDatabase.LoadAssetAtPath<MeleeWeaponData>(MeleePath);
        if (data == null)
        {
            data = ScriptableObject.CreateInstance<MeleeWeaponData>();
            data.name = "Lance_MeleeWeaponData";
            AssetDatabase.CreateAsset(data, MeleePath);
        }

        data.meleeClass = MeleeClass.Lance;
        data.twoHanded = true;
        data.requiredStrength = 18;
        data.weightKg = 3.5f;
        data.reachMeters = 2.2f;
        data.lightStyle = CombatAttackStyle.SwordLightB;
        data.heavyStyle = CombatAttackStyle.SwordHeavyA;
        data.takedown = TakedownKind.None;
        data.holdStyle = MeleeHoldStyle.Melee2H;
        EditorUtility.SetDirty(data);
        return data;
    }

    private static WeaponData EnsureWeaponData(MeleeWeaponData melee)
    {
        var data = AssetDatabase.LoadAssetAtPath<WeaponData>(WeaponPath);
        if (data == null)
        {
            data = ScriptableObject.CreateInstance<WeaponData>();
            data.name = "Lance_WeaponData";
            AssetDatabase.CreateAsset(data, WeaponPath);
        }

        data.weaponId = WeaponId;
        data.displayName = "Lance";
        data.weaponCategory = WeaponCategory.Melee;
        data.baseDamage = 10f;
        data.effectiveRange = 2.2f;
        data.fireRate = 1.4f;
        data.magazineSize = 1;
        data.animationProfileId = "melee";
        data.meleeWeaponData = melee;
        EditorUtility.SetDirty(data);
        return data;
    }

    private static ItemDefinition EnsureItem(GameObject prefab, WeaponData weapon)
    {
        var item = AssetDatabase.LoadAssetAtPath<ItemDefinition>(ItemPath);
        if (item == null)
        {
            item = ScriptableObject.CreateInstance<ItemDefinition>();
            item.name = "Lance";
            AssetDatabase.CreateAsset(item, ItemPath);
        }

        item.itemId = ItemId;
        item.displayName = "Lance";
        item.description = "A long couched lance. Devastating from a galloping horse, a weak poke on foot.";
        item.itemType = ItemType.Weapon;
        item.weight = 3.5f;
        item.stackable = false;
        item.maxStack = 1;
        item.equippedVisualPrefab = prefab;
        item.equippedWeaponData = weapon;
        item.sheathedSlot = WeaponSlot.Back;
        item.canBeSheathed = true;
        item.slotOffsets = new[] { WeaponVisualOffset.Default(WeaponSlot.Hand_R) };
        EditorUtility.SetDirty(item);
        return item;
    }

    /// <summary>Links whatever already existed, so a hand-authored ItemDefinition is repaired too.</summary>
    private static void LinkExisting(MeleeWeaponData melee, WeaponData weapon, ItemDefinition item, GameObject prefab)
    {
        if (weapon != null && weapon.meleeWeaponData != melee)
        {
            weapon.meleeWeaponData = melee;
            EditorUtility.SetDirty(weapon);
        }

        if (item == null) return;
        if (item.equippedWeaponData != weapon)
        {
            item.equippedWeaponData = weapon;
            EditorUtility.SetDirty(item);
        }

        if (item.equippedVisualPrefab != prefab)
        {
            item.equippedVisualPrefab = prefab;
            EditorUtility.SetDirty(item);
        }
    }

    private static void AppendRegistries(StringBuilder sb, ItemDefinition item, bool register)
    {
        var guids = AssetDatabase.FindAssets("t:ItemSaveRegistry");
        if (guids.Length == 0)
        {
            sb.AppendLine("    ItemSaveRegistry: none in project (item not registered for saves)");
            return;
        }

        for (var i = 0; i < guids.Length; i++)
        {
            var path = AssetDatabase.GUIDToAssetPath(guids[i]);
            var registry = AssetDatabase.LoadAssetAtPath<ItemSaveRegistry>(path);
            if (registry == null) continue;

            registry.items ??= new List<ItemDefinition>();
            var present = item != null && registry.items.Contains(item);
            if (!present && register && item != null)
            {
                registry.items.Add(item);
                EditorUtility.SetDirty(registry);
                Save(registry);
                present = true;
            }

            sb.AppendLine("    ItemSaveRegistry " + path + ": "
                          + (present
                              ? "item present, entries=" + registry.items.Count
                              : register ? "item not created" : "item MISSING (run Run)"));
        }
    }

    private static bool IsRegistered(ItemDefinition item)
    {
        if (item == null) return false;

        var guids = AssetDatabase.FindAssets("t:ItemSaveRegistry");
        for (var i = 0; i < guids.Length; i++)
        {
            var registry = AssetDatabase.LoadAssetAtPath<ItemSaveRegistry>(
                AssetDatabase.GUIDToAssetPath(guids[i]));
            if (registry != null && registry.items != null && registry.items.Contains(item)) return true;
        }

        return false;
    }

    private static string CodeRowState()
    {
        var row = MeleeWeaponDefaults.For(ItemId);
        return string.IsNullOrEmpty(row.ItemId) ? "row MISSING (add at source)" : "row present";
    }

    private static bool Check(StringBuilder sb, string label, bool passed)
    {
        sb.AppendLine("  " + (passed ? "PASS " : "FAIL ") + label);
        return passed;
    }

    private static void Save(UnityEngine.Object asset)
    {
        if (asset != null) AssetDatabase.SaveAssetIfDirty(asset);
    }

    private static bool Exists(string path)
    {
        return AssetDatabase.LoadAssetAtPath<UnityEngine.Object>(path) != null;
    }

    private static void EnsureFolders()
    {
        EnsureFolder(Root);
        EnsureFolder(ModelFolder);
        EnsureFolder(DataFolder);
    }

    private static void EnsureFolder(string path)
    {
        if (AssetDatabase.IsValidFolder(path)) return;

        var parent = path.Substring(0, path.LastIndexOf('/'));
        var leaf = path.Substring(path.LastIndexOf('/') + 1);
        EnsureFolder(parent);
        AssetDatabase.CreateFolder(parent, leaf);
    }
}
