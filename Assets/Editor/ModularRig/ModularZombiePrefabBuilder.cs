using System;
using System.IO;
using UnityEditor;
using UnityEditorInternal;
using UnityEngine;
using Zombera.AI;
using Zombera.Characters.Modular;
using Zombera.Data;

namespace Zombera.Editor.ModularRig
{
    /// <summary>
    ///     Builds owned <c>ModularZombie_Male.prefab</c> and <c>ModularZombie_Female.prefab</c> from
    ///     <c>Base_Male.prefab</c>/<c>Base_Female.prefab</c> plus the shipped zombie gameplay stack
    ///     (<see cref="ZombieAI"/>, <see cref="ZombieStateMachine"/>, <see cref="ZombieAnimationController"/>,
    ///     <see cref="ModularZombieAppearance"/>), and wires them into <c>Resources/UmaZombieBodyCatalog.asset</c>
    ///     while preserving every civilian-to-zombie <c>bodyId</c> mapping.
    /// </summary>
    public static class ModularZombiePrefabBuilder
    {
        public const string ZombiesPrefabsRoot = ModularRigAssetImporter.PrefabsRoot + "/Zombies";
        public const string MaleZombiePrefabPath = ZombiesPrefabsRoot + "/ModularZombie_Male.prefab";
        public const string FemaleZombiePrefabPath = ZombiesPrefabsRoot + "/ModularZombie_Female.prefab";
        private const string TemplateZombiePath = "Assets/00_Inbox/Characters/UmaZombies/Twins/Zombie_HumanMale_20261027.prefab";
        private const string BodyCatalogPath = "Assets/01_Game/00_Framework/AI/Resources/UmaZombieBodyCatalog.asset";
        private const string NurseTypePath = "Assets/01_Game/04_Zombies/Assets/Nurse/ZT_Nurse_Stalker.asset";

        [MenuItem("Tools/Zombera/Modular Rig/Build Modular Zombie Prefabs & Wire Catalog")]
        public static string BuildAndWireAll()
        {
            ModularRigAssetImporter.EnsureFolder(ZombiesPrefabsRoot);

            var template = AssetDatabase.LoadAssetAtPath<GameObject>(TemplateZombiePath);
            if (template == null)
                throw new FileNotFoundException("Zombie gameplay template prefab missing.", TemplateZombiePath);

            var catalog = ModularCharacterCatalog.LoadDefault();
            if (catalog == null || catalog.MaleBasePrefab == null || catalog.FemaleBasePrefab == null)
                throw new InvalidOperationException("ModularCharacterCatalog base prefabs must be imported first.");

            var malePrefab = BuildModularZombiePrefab(
                catalog.MaleBasePrefab, template, MaleZombiePrefabPath, "ModularZombie_Male");
            var femalePrefab = BuildModularZombiePrefab(
                catalog.FemaleBasePrefab, template, FemaleZombiePrefabPath, "ModularZombie_Female");

            var wiredCatalogEntries = WireZombieBodyCatalog(malePrefab, femalePrefab);
            WireFallbackZombieType(NurseTypePath, femalePrefab);

            AssetDatabase.SaveAssets();
            AssetDatabase.Refresh(ImportAssetOptions.ForceSynchronousImport);

            var summary =
                $"Built ModularZombie_Male & ModularZombie_Female prefabs and wired {wiredCatalogEntries} catalog entries.";
            Debug.Log("[ModularZombiePrefabBuilder] " + summary);
            return summary;
        }

        private static GameObject BuildModularZombiePrefab(
            GameObject baseBodyPrefab,
            GameObject templatePrefab,
            string outPrefabPath,
            string prefabName)
        {
            var templateInst = (GameObject)PrefabUtility.InstantiatePrefab(templatePrefab);
            var targetInst = (GameObject)PrefabUtility.InstantiatePrefab(baseBodyPrefab);
            try
            {
                PrefabUtility.UnpackPrefabInstance(templateInst, PrefabUnpackMode.Completely, InteractionMode.AutomatedAction);
                PrefabUtility.UnpackPrefabInstance(targetInst, PrefabUnpackMode.Completely, InteractionMode.AutomatedAction);
                targetInst.name = prefabName;
                targetInst.layer = templateInst.layer;
                targetInst.tag = templateInst.tag;

                var templateAnim = templateInst.GetComponent<Animator>();
                var targetAnim = targetInst.GetComponent<Animator>();
                if (templateAnim != null && targetAnim != null)
                {
                    targetAnim.runtimeAnimatorController = templateAnim.runtimeAnimatorController;
                    targetAnim.applyRootMotion = templateAnim.applyRootMotion;
                    targetAnim.updateMode = templateAnim.updateMode;
                    targetAnim.cullingMode = templateAnim.cullingMode;
                }

                CopyGameplayComponents(templateInst, targetInst);
                RemapInternalReferences(templateInst, targetInst);

                var appearance = targetInst.GetComponent<ModularZombieAppearance>()
                                 ?? targetInst.AddComponent<ModularZombieAppearance>();
                WireAppearanceRigReference(appearance, targetInst.GetComponent<ModularCharacterRig>());

                var saved = PrefabUtility.SaveAsPrefabAsset(targetInst, outPrefabPath);
                if (saved == null)
                    throw new InvalidOperationException("Failed to save zombie prefab at " + outPrefabPath);
                return saved;
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(templateInst);
                UnityEngine.Object.DestroyImmediate(targetInst);
            }
        }

        private static void CopyGameplayComponents(GameObject template, GameObject target)
        {
            var comps = template.GetComponents<Component>();
            for (var i = 0; i < comps.Length; i++)
            {
                var c = comps[i];
                if (c == null) continue;
                if (c is Transform || c is Animator || c is LODGroup) continue;

                ComponentUtility.CopyComponent(c);
                ComponentUtility.PasteComponentAsNew(target);
            }
        }

        private static void RemapInternalReferences(GameObject template, GameObject target)
        {
            var targetComps = target.GetComponents<Component>();
            for (var i = 0; i < targetComps.Length; i++)
            {
                var tc = targetComps[i];
                if (tc == null) continue;

                var so = new SerializedObject(tc);
                var it = so.GetIterator();
                var dirty = false;

                while (it.NextVisible(true))
                {
                    if (it.propertyType != SerializedPropertyType.ObjectReference) continue;
                    var val = it.objectReferenceValue;
                    if (val == null) continue;

                    if (ReferenceEquals(val, template))
                    {
                        it.objectReferenceValue = target;
                        dirty = true;
                        continue;
                    }

                    if (val is Component srcComp && srcComp.gameObject == template)
                    {
                        var replacement = target.GetComponent(srcComp.GetType());
                        if (replacement != null)
                        {
                            it.objectReferenceValue = replacement;
                            dirty = true;
                        }
                    }
                }

                if (dirty) so.ApplyModifiedPropertiesWithoutUndo();
            }
        }

        private static void WireAppearanceRigReference(ModularZombieAppearance appearance, ModularCharacterRig rig)
        {
            if (appearance == null || rig == null) return;
            var so = new SerializedObject(appearance);
            var prop = so.FindProperty("_rig");
            if (prop != null)
            {
                prop.objectReferenceValue = rig;
                so.ApplyModifiedPropertiesWithoutUndo();
            }
        }

        private static int WireZombieBodyCatalog(GameObject maleZombiePrefab, GameObject femaleZombiePrefab)
        {
            var catalog = AssetDatabase.LoadAssetAtPath<UmaZombieBodyCatalog>(BodyCatalogPath);
            if (catalog == null)
            {
                Debug.LogWarning("[ModularZombiePrefabBuilder] UmaZombieBodyCatalog not found at " + BodyCatalogPath);
                return 0;
            }

            var so = new SerializedObject(catalog);
            var entriesProp = so.FindProperty("_entries");
            if (entriesProp == null || !entriesProp.isArray) return 0;

            var wired = 0;
            for (var i = 0; i < entriesProp.arraySize; i++)
            {
                var elem = entriesProp.GetArrayElementAtIndex(i);
                var raceProp = elem.FindPropertyRelative("race");
                var prefabProp = elem.FindPropertyRelative("zombiePrefab");
                if (prefabProp == null) continue;

                var race = raceProp != null ? raceProp.stringValue : string.Empty;
                var isFemale = race.IndexOf("Female", StringComparison.OrdinalIgnoreCase) >= 0;
                prefabProp.objectReferenceValue = isFemale ? femaleZombiePrefab : maleZombiePrefab;
                wired++;
            }

            so.ApplyModifiedPropertiesWithoutUndo();
            EditorUtility.SetDirty(catalog);
            return wired;
        }

        private static void WireFallbackZombieType(string assetPath, GameObject prefab)
        {
            var zt = AssetDatabase.LoadAssetAtPath<ZombieType>(assetPath);
            if (zt == null || prefab == null) return;

            var so = new SerializedObject(zt);
            var prop = so.FindProperty("prefab") ?? so.FindProperty("zombiePrefab");
            if (prop != null && prop.objectReferenceValue == null)
            {
                prop.objectReferenceValue = prefab;
                so.ApplyModifiedPropertiesWithoutUndo();
                EditorUtility.SetDirty(zt);
            }
        }
    }
}

