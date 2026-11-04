// P9 run_script entry: authors the three melee items Crafting's recipes already output but no asset
// defines (weapon_machete, weapon_spear, weapon_spiked_bat). Those recipes stay hidden until the ids
// resolve (CraftOutputGuard.HasAllOutputs + InventoryRuntime.TryGetDefinition).
// Idempotent: every asset is loaded by path and every field compared to the spec, so a second Run
// writes nothing. Saves ONLY changed assets with SaveAssetIfDirty; never SaveAssets/Refresh, never a
// scene, never a .meta (Unity generates those). The registry change is APPEND-ONLY.
// Refuses before writing when the AssetDatabase still knows a deleted path (no import since a previous
// slot), and refuses before the registry when any asset's ON-DISK bytes do not contain the value the
// script just wrote. A blank itemId therefore can never reach ItemSaveRegistry.
//   run_script --file <path> --entry AddCraftedMeleeItems.DryRun|Run|Verify
// Values and provenance: artifacts/melee/p9/values.md. No mesh/icon/prefab exists; none is invented.
using System;
using System.Collections.Generic;
using System.IO;
using UnityEditor;
using UnityEngine;
using Zombera.Combat;
using Zombera.Combat.Melee;
using Zombera.Data;
using Zombera.Inventory;

public static class AddCraftedMeleeItems
{
    private const string MeleeRoot = "Assets/01_Game/05_Combat/Weapons/Melee";
    private const string RegistryPath = "Assets/02_Shared/ScriptableObjects/Items/ItemSaveRegistry.asset";
    private const string Tag = "[AddCraftedMeleeItems]";

    private sealed class Spec
    {
        public string Name, ItemId, DisplayName;
        public MeleeClass Class;
        public bool TwoHanded;
        public int Strength;
        public float WeightKg, Reach;
        public CombatAttackStyle Light, Heavy;
        public TakedownKind Takedown;
        public MeleeHoldStyle Hold;
        public int Economy;
        public string Folder => MeleeRoot + "/" + Name;
        public string DataFolder => Folder + "/Data";
        public string ItemPath => DataFolder + "/" + Name + ".asset";
        public string WeaponPath => DataFolder + "/" + Name + "_WeaponData.asset";
        public string MeleePath => DataFolder + "/" + Name + "_MeleeWeaponData.asset";
    }

    private sealed class Diff
    {
        public readonly List<string> Lines = new List<string>();
        public void Text(string f, string a, string e) { if (!string.Equals(a ?? "", e ?? "", StringComparison.Ordinal)) Lines.Add(f + ": '" + (a ?? "(null)") + "' != '" + (e ?? "(null)") + "'"); }
        public void Int(string f, int a, int e) { if (a != e) Lines.Add(f + ": " + a + " != " + e); }
        public void Bool(string f, bool a, bool e) { if (a != e) Lines.Add(f + ": " + a + " != " + e); }
        public void Float(string f, float a, float e) { if (Mathf.Abs(a - e) > 1e-6f) Lines.Add(f + ": " + a.ToString("R") + " != " + e.ToString("R")); }
        public void Same(string f, UnityEngine.Object a, UnityEngine.Object e) { if (a != e) Lines.Add(f + ": " + NameOf(a) + " != " + NameOf(e)); }
        public void None(string f, UnityEngine.Object a) { if (a != null) Lines.Add(f + ": expected none, found " + NameOf(a)); }
        public void Empty(string f, Array a) { var n = a == null ? 0 : a.Length; if (n != 0) Lines.Add(f + ": expected empty, found " + n); }
        public void Vec(string f, Vector3 a, Vector3 e) { if ((a - e).sqrMagnitude > 1e-12f) Lines.Add(f + ": " + a + " != " + e); }
        public void Zero(string f, Vector3 a) { Vec(f, a, Vector3.zero); }
    }

    // Class rows are MeleeClassProfiles + the nearest existing weapon's MeleeWeaponData; prices are
    // Money Trade's. Machete <- Katana (Blade 1H); Spear <- Katana numbers, 2H per the P9 brief;
    // Spiked bat <- SledgeHammer (the only Blunt row, which is 2H). See values.md.
    private static readonly Spec[] Specs =
    {
        new Spec { Name = "Machete", ItemId = "weapon_machete", DisplayName = "Machete",
            Class = MeleeClass.Blade, TwoHanded = false, Strength = 10, WeightKg = 1.2f, Reach = 1.7f,
            Light = CombatAttackStyle.SwordSlash, Heavy = CombatAttackStyle.SwordHeavyA,
            Takedown = TakedownKind.Assassinate, Hold = MeleeHoldStyle.Melee1H, Economy = 40 },
        new Spec { Name = "Spear", ItemId = "weapon_spear", DisplayName = "Spear",
            Class = MeleeClass.Blade, TwoHanded = true, Strength = 10, WeightKg = 1.2f, Reach = 1.7f,
            Light = CombatAttackStyle.SwordSlash, Heavy = CombatAttackStyle.SwordHeavyA,
            Takedown = TakedownKind.Assassinate, Hold = MeleeHoldStyle.Melee2H, Economy = 25 },
        new Spec { Name = "SpikedBat", ItemId = "weapon_spiked_bat", DisplayName = "Spiked Bat",
            Class = MeleeClass.Blunt, TwoHanded = true, Strength = 40, WeightKg = 4.5f, Reach = 1.6f,
            Light = CombatAttackStyle.BluntLight, Heavy = CombatAttackStyle.BluntHeavy,
            Takedown = TakedownKind.Knockout, Hold = MeleeHoldStyle.Melee2H, Economy = 37 }
    };

    private static int _writtenStateProblems;
    private static int _registryAdded;

    public static void DryRun() { Debug.Log(Tag + " DRY RUN - writes nothing"); Process(false, false); }
    public static void Run() { Debug.Log(Tag + " RUN"); Process(true, false); }
    public static void Verify() { Debug.Log(Tag + " VERIFY"); Process(false, true); }

    private static void Process(bool write, bool verify)
    {
        var problems = 0;
        var created = 0;
        var updated = 0;
        var items = new List<ItemDefinition>(Specs.Length);
        if (write) { _registryAdded = 0; _writtenStateProblems = 0; }
        problems += ValidateSpecs();
        if (write && problems > 0)
        {
            Debug.LogError(Tag + " RUN REFUSED: a spec id or path is wrong; nothing written, registry untouched.");
            return;
        }
        if (write || verify)
        {
            var stale = StaleEditorState();
            if (write && stale > 0)
            {
                Debug.LogError(Tag + " RUN REFUSED: stale editor state before any write (run `unity recompile` first); no asset and no registry entry touched.");
                return;
            }
            problems += stale;
        }
        for (var i = 0; i < Specs.Length; i++)
        {
            var spec = Specs[i];
            var item = AssetDatabase.LoadAssetAtPath<ItemDefinition>(spec.ItemPath);
            var weapon = AssetDatabase.LoadAssetAtPath<WeaponData>(spec.WeaponPath);
            var melee = AssetDatabase.LoadAssetAtPath<MeleeWeaponData>(spec.MeleePath);
            var made = false;
            if (write)
            {
                EnsureFolder(spec.Folder);
                EnsureFolder(spec.DataFolder);
                made |= Ensure(spec.MeleePath, ref melee);
                made |= Ensure(spec.WeaponPath, ref weapon);
                made |= Ensure(spec.ItemPath, ref item);
                if (made) created++;
                var changed = Apply(spec, item, weapon, melee);
                if (changed || made)
                {
                    if (changed && !made) updated++;
                    LogItemBinding(spec, "before save", item);
                    Save(melee); Save(weapon); Save(item);
                    LogItemBinding(spec, "after save", item);
                }
            }
            var diffs = Compare(spec, item, weapon, melee);
            Report(spec, item, weapon, melee, diffs, made, write, verify);
            problems += diffs.Lines.Count;
            if (write && diffs.Lines.Count == 0)
            {
                var written = VerifyWritten(spec, item, weapon, melee);
                if (written > 0) { _writtenStateProblems += written; Debug.LogError(Tag + " " + spec.Name + " WRITTEN STATE FAIL " + spec.ItemPath); }
                else items.Add(item);
            }
            else if (!write && item != null) items.Add(item);
        }
        if (write && _writtenStateProblems > 0)
        {
            Debug.LogError(Tag + " RUN REFUSED: written state does not match the spec; registry " + RegistryPath + " untouched. Run `unity recompile` and rerun.");
        }
        else
        {
            problems += ProcessRegistry(items, write);
        }
        // Unique-id scan needs the assets to exist. In DryRun nothing has been created yet, so it would
        // log one LogError per item and contradict "0 writes, 3 would create". Run it for Run/Verify only.
        if (write || verify) problems += ProcessUniqueIds();
        if (verify)
        {
            if (problems == 0) Debug.Log(Tag + " VERIFY PASS assets=9 items=3 registryEntries=3 differences=0");
            else Debug.LogError(Tag + " VERIFY FAIL differences=" + problems);
            return;
        }
        if (write && (problems > 0 || _writtenStateProblems > 0))
            Debug.LogError(Tag + " RUN FAIL differences=" + problems + " writtenStateProblems=" + _writtenStateProblems);
        else if (write) Debug.Log(Tag + " RUN OK created=" + created + " updated=" + updated + " registryAdded=" + _registryAdded + " (no SaveAssets, no Refresh)");
        else Debug.Log(Tag + " DRY RUN complete - nothing written");
    }

    private static void Report(Spec spec, ItemDefinition item, WeaponData weapon, MeleeWeaponData melee,
        Diff diffs, bool made, bool write, bool verify)
    {
        if (diffs.Lines.Count == 0)
        {
            Debug.Log(Tag + " " + spec.Name + ": " + (made ? "created" : "exists, matches") + " -> " + spec.ItemPath + ", " + spec.WeaponPath + ", " + spec.MeleePath);
            return;
        }
        for (var i = 0; i < diffs.Lines.Count; i++) Debug.Log(Tag + "   " + spec.Name + " " + diffs.Lines[i]);
        if (verify) Debug.LogError(Tag + " " + spec.Name + " FAIL " + spec.ItemPath + " differences=" + diffs.Lines.Count);
        else if (write)
        {
            Debug.LogError(Tag + " " + spec.Name + " still differs after write: " + spec.ItemPath);
            _writtenStateProblems += diffs.Lines.Count;
        }
        else Debug.Log(Tag + " " + spec.Name + " would " + (item == null || weapon == null || melee == null ? "create" : "update") + " differences=" + diffs.Lines.Count);
    }

    // CreateAsset serializes the field initializers and leaves the import pending; the object returned by
    // CreateInstance is NOT established as the path's asset until that import settles. Import exactly this
    // one path, synchronously, then load a FRESH reference and write to that: the write and the save then
    // address the same object the database owns. No SaveAssets, no Refresh (a project-wide Refresh is what
    // run 2 did around the deletion and cannot be relied on to settle a single path).
    private static bool Ensure<T>(string path, ref T asset) where T : ScriptableObject
    {
        if (asset != null) return false;
        var created = ScriptableObject.CreateInstance<T>();
        AssetDatabase.CreateAsset(created, path);
        if (File.Exists(Absolute(path)))
            AssetDatabase.ImportAsset(path, ImportAssetOptions.ForceSynchronousImport);
        var fresh = AssetDatabase.LoadAssetAtPath<T>(path);
        if (fresh == null)
        {
            Debug.LogError(Tag + " CREATE: '" + path + "' did not load after ImportAsset (Contains=" +
                           AssetDatabase.Contains(created) + ", GetAssetPath='" + AssetDatabase.GetAssetPath(created) +
                           "'); writing the created instance but the read-back after save will refuse it.");
            asset = created;
            return true;
        }
        asset = fresh;
        Debug.Log(Tag + " CREATE: '" + path + "' imported and reloaded (fresh instanceId=" + fresh.GetInstanceID() +
                  ", GetAssetPath='" + AssetDatabase.GetAssetPath(fresh) + "')");
        return true;
    }

    // Names the mechanism on a failure: is the object the path's asset (Contains/GetAssetPath), which
    // instance is being written (instanceId), and what the FILE currently says its itemId is.
    private static void LogItemBinding(Spec spec, string stage, ItemDefinition item)
    {
        if (item == null)
        {
            Debug.Log(Tag + " BIND " + spec.Name + " " + stage + ": item=(null)");
            return;
        }
        Debug.Log(Tag + " BIND " + spec.Name + " " + stage + ": instanceId=" + item.GetInstanceID() +
                  " Contains=" + AssetDatabase.Contains(item) +
                  " GetAssetPath='" + AssetDatabase.GetAssetPath(item) + "'" +
                  " item.itemId='" + item.itemId + "' fileItemId='" + FileToken(spec.ItemPath, "itemId:") + "'");
    }

    private static string FileToken(string path, string token)
    {
        var full = Absolute(path);
        if (!File.Exists(full)) return "(no file)";
        var lines = File.ReadAllLines(full);
        for (var i = 0; i < lines.Length; i++)
            if (lines[i].TrimStart().StartsWith(token, StringComparison.Ordinal)) return lines[i].Trim();
        return "(absent)";
    }

    private static void Save(UnityEngine.Object asset)
    {
        if (asset == null) return;
        EditorUtility.SetDirty(asset);
        AssetDatabase.SaveAssetIfDirty(asset);
    }

    private static void EnsureFolder(string path)
    {
        if (AssetDatabase.IsValidFolder(path)) return;
        var slash = path.LastIndexOf('/');
        var parent = path.Substring(0, slash);
        EnsureFolder(parent);
        AssetDatabase.CreateFolder(parent, path.Substring(slash + 1));
    }

    private static int ValidateSpecs()
    {
        var problems = 0;
        var seen = new HashSet<string>(StringComparer.Ordinal);
        for (var i = 0; i < Specs.Length; i++)
        {
            var s = Specs[i];
            if (string.IsNullOrWhiteSpace(s.ItemId) || string.IsNullOrWhiteSpace(s.Name) || string.IsNullOrWhiteSpace(s.DisplayName))
            {
                Debug.LogError(Tag + " spec " + i + " has a blank id/name/displayName; refusing.");
                problems++;
                continue;
            }
            if (!s.ItemPath.StartsWith(MeleeRoot + "/", StringComparison.Ordinal) || !s.ItemPath.EndsWith("/Data/" + s.Name + ".asset", StringComparison.Ordinal))
            {
                Debug.LogError(Tag + " spec " + s.Name + " item path is wrong: " + s.ItemPath);
                problems++;
            }
            var dup = false;
            if (!seen.Add(s.ItemPath)) dup = true;
            if (!seen.Add(s.WeaponPath)) dup = true;
            if (!seen.Add(s.MeleePath)) dup = true;
            if (dup) { Debug.LogError(Tag + " spec " + s.Name + " reuses a path"); problems++; }
        }
        return problems;
    }

    // A real disagreement is only one of two states: a file on disk the database has not imported, or an
    // object that still loads for a path with no file. AssetPathToGUID's DEFAULT options read the retained
    // path-to-GUID memory, which outlives a deletion AND a Refresh (that is what made 9 deleted paths look
    // registered in p9 run 2); OnlyExistingAssets consults the actual asset table, and the load must be the
    // main asset, not a remembered mapping.
    private static int StaleEditorState()
    {
        var problems = 0;
        for (var i = 0; i < Specs.Length; i++)
        {
            problems += StalePath(Specs[i].ItemPath);
            problems += StalePath(Specs[i].WeaponPath);
            problems += StalePath(Specs[i].MeleePath);
        }
        return problems;
    }

    private static int StalePath(string path)
    {
        var onDisk = File.Exists(Absolute(path));
        var guid = AssetDatabase.AssetPathToGUID(path, AssetPathToGUIDOptions.OnlyExistingAssets);
        var known = !string.IsNullOrEmpty(guid);
        var loaded = AssetDatabase.LoadMainAssetAtPath(path);
        var loadedTyped = AssetDatabase.LoadAssetAtPath<UnityEngine.Object>(path);
        if (onDisk && !known)
        {
            Debug.LogError(Tag + " STALE EDITOR STATE: '" + path + "' exists on disk but is not imported " +
                "(OnlyExistingAssets GUID empty). Run `unity recompile` and retry; refusing to overwrite an unimported file.");
            return 1;
        }
        if (!onDisk && (loaded != null || loadedTyped != null))
        {
            Debug.LogError(Tag + " STALE EDITOR STATE: '" + path + "' loads an asset (GUID " + guid +
                ") but has no file on disk. Run `unity recompile` and retry; refusing to write.");
            return 1;
        }
        return 0;
    }

    private static string Absolute(string assetPath)
    {
        var project = Directory.GetParent(Application.dataPath).FullName;
        return Path.Combine(project, assetPath.Replace('/', Path.DirectorySeparatorChar));
    }

    // The object Apply wrote must be the asset at the path, and the file must already contain the
    // value. This is what proves a save landed instead of trusting the in-memory instance.
    private static int VerifyWritten(Spec s, ItemDefinition item, WeaponData weapon, MeleeWeaponData melee)
    {
        var problems = 0;
        problems += VerifyFile(s.ItemPath, item, "itemId: " + s.ItemId);
        problems += VerifyFile(s.WeaponPath, weapon, "weaponId: " + s.ItemId + "_default");
        problems += VerifyFile(s.MeleePath, melee, "requiredStrength: " + s.Strength);
        return problems;
    }

    private static int VerifyFile<T>(string path, T asset, string token) where T : UnityEngine.Object
    {
        if (asset == null)
        {
            Debug.LogError(Tag + " WRITTEN STATE: '" + path + "' has no in-memory object");
            return 1;
        }
        var registered = AssetDatabase.GetAssetPath(asset);
        if (!string.Equals(registered, path, StringComparison.Ordinal))
        {
            Debug.LogError(Tag + " WRITTEN STATE: '" + path + "' is not the object the script wrote (its asset path is '" + (registered ?? "") + "')");
            return 1;
        }
        var full = Absolute(path);
        if (!File.Exists(full))
        {
            Debug.LogError(Tag + " WRITTEN STATE: '" + path + "' was not written to disk");
            return 1;
        }
        if (File.ReadAllText(full).IndexOf(token, StringComparison.Ordinal) < 0)
        {
            Debug.LogError(Tag + " WRITTEN STATE: '" + path + "' does not contain '" + token + "' on disk; the save did not land (stale import?).");
            return 1;
        }
        return 0;
    }

    private static bool Apply(Spec s, ItemDefinition item, WeaponData weapon, MeleeWeaponData melee)
    {
        if (item == null || weapon == null || melee == null) return false;
        var changed = false;
        changed |= SetInt((int)melee.meleeClass, (int)s.Class, v => melee.meleeClass = (MeleeClass)v);
        changed |= SetBool(melee.twoHanded, s.TwoHanded, v => melee.twoHanded = v);
        changed |= SetInt(melee.requiredStrength, s.Strength, v => melee.requiredStrength = v);
        changed |= SetFloat(melee.weightKg, s.WeightKg, v => melee.weightKg = v);
        changed |= SetFloat(melee.reachMeters, s.Reach, v => melee.reachMeters = v);
        changed |= SetInt((int)melee.lightStyle, (int)s.Light, v => melee.lightStyle = (CombatAttackStyle)v);
        changed |= SetInt((int)melee.heavyStyle, (int)s.Heavy, v => melee.heavyStyle = (CombatAttackStyle)v);
        changed |= SetFloat(melee.staminaLight, 0f, v => melee.staminaLight = v);
        changed |= SetFloat(melee.staminaHeavy, 0f, v => melee.staminaHeavy = v);
        changed |= SetFloat(melee.grazeDamageFraction, 0f, v => melee.grazeDamageFraction = v);
        changed |= SetInt((int)melee.takedown, (int)s.Takedown, v => melee.takedown = (TakedownKind)v);
        changed |= SetInt((int)melee.holdStyle, (int)s.Hold, v => melee.holdStyle = (MeleeHoldStyle)v);
        changed |= SetText(weapon.weaponId, s.ItemId + "_default", v => weapon.weaponId = v);
        changed |= SetText(weapon.displayName, s.DisplayName, v => weapon.displayName = v);
        changed |= SetInt((int)weapon.weaponCategory, (int)WeaponCategory.Melee, v => weapon.weaponCategory = (WeaponCategory)v);
        changed |= SetFloat(weapon.baseDamage, 18f, v => weapon.baseDamage = v);
        changed |= SetFloat(weapon.effectiveRange, 2f, v => weapon.effectiveRange = v);
        changed |= SetFloat(weapon.fireRate, 1.4f, v => weapon.fireRate = v);
        changed |= SetInt(weapon.magazineSize, 1, v => weapon.magazineSize = v);
        changed |= SetFloat(weapon.recoilForce, 0f, v => weapon.recoilForce = v);
        changed |= SetFloat(weapon.spreadAngle, 0f, v => weapon.spreadAngle = v);
        changed |= SetFloat(weapon.reloadTimeSeconds, 0f, v => weapon.reloadTimeSeconds = v);
        changed |= SetText(weapon.animationProfileId, "melee", v => weapon.animationProfileId = v);
        changed |= SetRef(weapon.bowWeaponData, null, v => weapon.bowWeaponData = v);
        changed |= SetRef(weapon.meleeWeaponData, melee, v => weapon.meleeWeaponData = v);
        changed |= SetText(item.itemId, s.ItemId, v => item.itemId = v);
        changed |= SetText(item.displayName, s.DisplayName, v => item.displayName = v);
        changed |= SetText(item.description, string.Empty, v => item.description = v);
        changed |= SetRef(item.inventoryIcon, null, v => item.inventoryIcon = v);
        changed |= SetRef(item.equippedVisualPrefab, null, v => item.equippedVisualPrefab = v);
        changed |= SetVec(item.equippedVisualLocalPosition, Vector3.zero, v => item.equippedVisualLocalPosition = v);
        changed |= SetVec(item.equippedVisualLocalEulerAngles, Vector3.zero, v => item.equippedVisualLocalEulerAngles = v);
        changed |= SetVec(item.equippedVisualLocalScale, Vector3.one, v => item.equippedVisualLocalScale = v);
        changed |= SetEmpty(ref item.hiddenBodyParts, v => item.hiddenBodyParts = v);
        changed |= SetRef(item.worldPickupPrefab, null, v => item.worldPickupPrefab = v);
        changed |= SetRef(item.equippedWeaponData, weapon, v => item.equippedWeaponData = v);
        changed |= SetRef(item.equippedArmorData, null, v => item.equippedArmorData = v);
        changed |= SetBool(item.enforceSpecificEquipSlot, false, v => item.enforceSpecificEquipSlot = v);
        changed |= SetInt((int)item.forcedEquipSlot, (int)EquipmentSlot.RightHand, v => item.forcedEquipSlot = (EquipmentSlot)v);
        changed |= SetInt((int)item.itemType, (int)ItemType.Weapon, v => item.itemType = (ItemType)v);
        changed |= SetFloat(item.weight, 1f, v => item.weight = v);
        changed |= SetBool(item.stackable, false, v => item.stackable = v);
        changed |= SetInt(item.maxStack, 1, v => item.maxStack = v);
        changed |= SetFloat(item.healAmount, 0f, v => item.healAmount = v);
        changed |= SetFloat(item.mealQuality, 1f, v => item.mealQuality = v);
        changed |= SetInt(item.economyValue, s.Economy, v => item.economyValue = v);
        changed |= SetInt((int)item.rarity, (int)ItemRarityTier.Common, v => item.rarity = (ItemRarityTier)v);
        changed |= SetEmpty(ref item.tags, v => item.tags = v);
        changed |= SetEmpty(ref item.statBonuses, v => item.statBonuses = v);
        changed |= SetEmpty(ref item.slotOffsets, v => item.slotOffsets = v);
        changed |= SetEmpty(ref item.additionalVisualPieces, v => item.additionalVisualPieces = v);
        changed |= SetVec(item.muzzleLocalPosition, Vector3.zero, v => item.muzzleLocalPosition = v);
        changed |= SetVec(item.muzzleLocalEulerAngles, Vector3.zero, v => item.muzzleLocalEulerAngles = v);
        return changed;
    }

    private static Diff Compare(Spec s, ItemDefinition item, WeaponData weapon, MeleeWeaponData melee)
    {
        var d = new Diff();
        if (melee == null) d.Lines.Add("MeleeWeaponData missing: " + s.MeleePath);
        if (weapon == null) d.Lines.Add("WeaponData missing: " + s.WeaponPath);
        if (item == null) d.Lines.Add("ItemDefinition missing: " + s.ItemPath);
        if (item == null || weapon == null || melee == null) return d;
        d.Int("meleeClass", (int)melee.meleeClass, (int)s.Class);
        d.Bool("twoHanded", melee.twoHanded, s.TwoHanded);
        d.Int("requiredStrength", melee.requiredStrength, s.Strength);
        d.Float("weightKg", melee.weightKg, s.WeightKg);
        d.Float("reachMeters", melee.reachMeters, s.Reach);
        d.Int("lightStyle", (int)melee.lightStyle, (int)s.Light);
        d.Int("heavyStyle", (int)melee.heavyStyle, (int)s.Heavy);
        d.Float("staminaLight", melee.staminaLight, 0f);
        d.Float("staminaHeavy", melee.staminaHeavy, 0f);
        d.Float("grazeDamageFraction", melee.grazeDamageFraction, 0f);
        d.Int("takedown", (int)melee.takedown, (int)s.Takedown);
        d.Int("holdStyle", (int)melee.holdStyle, (int)s.Hold);
        d.Text("weaponId", weapon.weaponId, s.ItemId + "_default");
        d.Text("displayName", weapon.displayName, s.DisplayName);
        d.Int("weaponCategory", (int)weapon.weaponCategory, (int)WeaponCategory.Melee);
        d.Float("baseDamage", weapon.baseDamage, 18f);
        d.Float("effectiveRange", weapon.effectiveRange, 2f);
        d.Float("fireRate", weapon.fireRate, 1.4f);
        d.Int("magazineSize", weapon.magazineSize, 1);
        d.Float("recoilForce", weapon.recoilForce, 0f);
        d.Float("spreadAngle", weapon.spreadAngle, 0f);
        d.Float("reloadTimeSeconds", weapon.reloadTimeSeconds, 0f);
        d.Text("animationProfileId", weapon.animationProfileId, "melee");
        d.None("bowWeaponData", weapon.bowWeaponData);
        d.Same("meleeWeaponData", weapon.meleeWeaponData, melee);
        d.Text("itemId", item.itemId, s.ItemId);
        d.Text("item.displayName", item.displayName, s.DisplayName);
        d.Text("description", item.description, string.Empty);
        d.None("inventoryIcon", item.inventoryIcon);
        d.None("equippedVisualPrefab", item.equippedVisualPrefab);
        d.Zero("equippedVisualLocalPosition", item.equippedVisualLocalPosition);
        d.Zero("equippedVisualLocalEulerAngles", item.equippedVisualLocalEulerAngles);
        d.Vec("equippedVisualLocalScale", item.equippedVisualLocalScale, Vector3.one);
        d.Empty("hiddenBodyParts", item.hiddenBodyParts);
        d.None("worldPickupPrefab", item.worldPickupPrefab);
        d.Same("equippedWeaponData", item.equippedWeaponData, weapon);
        d.None("equippedArmorData", item.equippedArmorData);
        d.Bool("enforceSpecificEquipSlot", item.enforceSpecificEquipSlot, false);
        d.Int("forcedEquipSlot", (int)item.forcedEquipSlot, (int)EquipmentSlot.RightHand);
        d.Int("itemType", (int)item.itemType, (int)ItemType.Weapon);
        d.Float("weight", item.weight, 1f);
        d.Bool("stackable", item.stackable, false);
        d.Int("maxStack", item.maxStack, 1);
        d.Float("healAmount", item.healAmount, 0f);
        d.Float("mealQuality", item.mealQuality, 1f);
        d.Int("economyValue", item.economyValue, s.Economy);
        d.Int("rarity", (int)item.rarity, (int)ItemRarityTier.Common);
        d.Empty("tags", item.tags);
        d.Empty("statBonuses", item.statBonuses);
        d.Empty("slotOffsets", item.slotOffsets);
        d.Empty("additionalVisualPieces", item.additionalVisualPieces);
        d.Zero("muzzleLocalPosition", item.muzzleLocalPosition);
        d.Zero("muzzleLocalEulerAngles", item.muzzleLocalEulerAngles);
        return d;
    }

    private static int ProcessRegistry(List<ItemDefinition> items, bool write)
    {
        var registry = AssetDatabase.LoadAssetAtPath<ItemSaveRegistry>(RegistryPath);
        if (registry == null) { Debug.LogError(Tag + " registry not found: " + RegistryPath); return 1; }
        if (write && !string.Equals(AssetDatabase.GetAssetPath(registry), RegistryPath, StringComparison.Ordinal))
        {
            Debug.LogError(Tag + " registry path mismatch; refusing to append: " + AssetDatabase.GetAssetPath(registry));
            return 1;
        }
        registry.items ??= new List<ItemDefinition>();
        var problems = 0;
        var pending = new List<ItemDefinition>();
        for (var i = 0; i < items.Count; i++)
        {
            var item = items[i];
            // The last line of defence: a blank id or an object that is not an asset can never be appended.
            if (item == null || string.IsNullOrWhiteSpace(item.itemId) || string.IsNullOrWhiteSpace(AssetDatabase.GetAssetPath(item)))
            {
                Debug.LogError(Tag + " registry: refusing '" + (item == null ? "(null)" : item.name) + "' id='" + (item == null ? "" : item.itemId) + "' (blank id or no asset path)");
                problems++;
                continue;
            }
            var matches = 0;
            ItemDefinition found = null;
            for (var j = 0; j < registry.items.Count; j++)
            {
                var entry = registry.items[j];
                if (entry == null || !string.Equals(entry.itemId, item.itemId, StringComparison.OrdinalIgnoreCase)) continue;
                matches++;
                found = entry;
            }
            if (matches == 0)
            {
                if (write) pending.Add(item);
                else Debug.Log(Tag + " registry: would append '" + item.itemId + "'");
                continue;
            }
            if (matches > 1) { Debug.LogError(Tag + " registry: '" + item.itemId + "' appears " + matches + " times"); problems++; continue; }
            if (found != item) { Debug.LogError(Tag + " registry: '" + item.itemId + "' is held by '" + found.name + "' (" + AssetDatabase.GetAssetPath(found) + ")"); problems++; }
            else Debug.Log(Tag + " registry: '" + item.itemId + "' present and points at " + AssetDatabase.GetAssetPath(item));
        }
        if (!write || pending.Count == 0) return problems;
        if (problems > 0)
        {
            Debug.LogError(Tag + " registry NOT modified: " + pending.Count + " append(s) withheld because of " + problems + " problem(s)");
            return problems;
        }
        for (var i = 0; i < pending.Count; i++)
        {
            registry.items.Add(pending[i]);
            _registryAdded++;
            Debug.Log(Tag + " registry: appended '" + pending[i].itemId + "' at index " + (registry.items.Count - 1));
        }
        EditorUtility.SetDirty(registry);
        AssetDatabase.SaveAssetIfDirty(registry);
        Debug.Log(Tag + " registry saved: entries=" + registry.items.Count + " added=" + _registryAdded);
        return problems;
    }

    private static int ProcessUniqueIds()
    {
        var problems = 0;
        var guids = AssetDatabase.FindAssets("t:ItemDefinition");
        for (var i = 0; i < Specs.Length; i++)
        {
            var matches = 0;
            string foundPath = null;
            for (var g = 0; g < guids.Length; g++)
            {
                var path = AssetDatabase.GUIDToAssetPath(guids[g]);
                var asset = AssetDatabase.LoadAssetAtPath<ItemDefinition>(path);
                if (asset == null || !string.Equals(asset.itemId, Specs[i].ItemId, StringComparison.Ordinal)) continue;
                matches++;
                foundPath = path;
            }
            if (matches != 1 || foundPath != Specs[i].ItemPath)
            {
                Debug.LogError(Tag + " unique id: '" + Specs[i].ItemId + "' matches=" + matches + " path='" + (foundPath ?? "(none)") + "', expected 1 at " + Specs[i].ItemPath);
                problems++;
            }
        }
        return problems;
    }

    private static bool SetText(string current, string expected, Action<string> set)
    { if (string.Equals(current ?? "", expected ?? "", StringComparison.Ordinal)) return false; set(expected); return true; }
    private static bool SetInt(int current, int expected, Action<int> set)
    { if (current == expected) return false; set(expected); return true; }
    private static bool SetBool(bool current, bool expected, Action<bool> set)
    { if (current == expected) return false; set(expected); return true; }
    private static bool SetFloat(float current, float expected, Action<float> set)
    { if (Mathf.Abs(current - expected) <= 1e-6f) return false; set(expected); return true; }
    private static bool SetVec(Vector3 current, Vector3 expected, Action<Vector3> set)
    { if ((current - expected).sqrMagnitude <= 1e-12f) return false; set(expected); return true; }
    private static bool SetRef<T>(T current, T expected, Action<T> set) where T : UnityEngine.Object
    { if (current == expected) return false; set(expected); return true; }
    private static bool SetEmpty<T>(ref T[] current, Action<T[]> set)
    { if (current != null && current.Length == 0) return false; set(Array.Empty<T>()); return true; }
    private static string NameOf(UnityEngine.Object value) => value != null ? value.name : "(none)";
}
