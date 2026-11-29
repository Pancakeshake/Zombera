using System;
using System.Collections.Generic;
using System.IO;
using UnityEditor;
using UnityEngine;
using Zombera.Characters.Modular;

namespace Zombera.Editor.ModularRig
{
    /// <summary>
    ///     Reads <c>catalog_manifest.json</c> emitted by <c>scripts/blender/BatchConvertClothingToModular.py</c>,
    ///     configures every converted garment/hair FBX + texture, builds its URP material and
    ///     <see cref="ModularGarmentDefinition"/> asset, and updates <c>Resources/ModularCharacterCatalog.asset</c>.
    /// </summary>
    public static class ModularGarmentManifestImporter
    {
        public const string ManifestPath =
            ModularRigAssetImporter.GarmentsModelsRoot + "/catalog_manifest.json";

        [Serializable]
        private sealed class ManifestRoot
        {
            public ManifestEntry[] garments;
        }

        [Serializable]
        private sealed class ManifestEntry
        {
            public string id;
            public string rawName;
            public string slot;
            public string hideBodyZones;
            public string hideWhenSevered;
            public bool attachToSeveredHead;
            public string albedoTex;
            public string normalTex;
            public string maleFbx;
            public string femaleFbx;
            public bool alphaClip;
            public float alphaCutoff;
        }

        [MenuItem("Tools/Zombera/Modular Rig/M3: Import Full Garment Manifest")]
        public static string ImportFromManifest()
        {
            if (!File.Exists(ManifestPath))
                return "FAILED: Manifest missing at " + ManifestPath;

            var json = File.ReadAllText(ManifestPath);
            var root = JsonUtility.FromJson<ManifestRoot>(json);
            if (root == null || root.garments == null || root.garments.Length == 0)
                return "FAILED: Manifest contains zero garments.";

            AssetDatabase.Refresh(ImportAssetOptions.ForceSynchronousImport);

            var shader = Shader.Find("Zombera/ModularCharacter");
            if (shader == null)
                throw new InvalidOperationException("Shader 'Zombera/ModularCharacter' not found.");

            ConfigureAllGarmentModelsAndTextures();

            var definitions = new List<ModularGarmentDefinition>(root.garments.Length);
            for (var i = 0; i < root.garments.Length; i++)
            {
                var entry = root.garments[i];
                if (entry == null || string.IsNullOrWhiteSpace(entry.id)) continue;

                var def = CreateOrUpdateDefinition(entry, shader);
                if (def != null) definitions.Add(def);
            }

            var catalog = AssetDatabase.LoadAssetAtPath<ModularCharacterCatalog>(ModularRigAssetImporter.CatalogAssetPath);
            if (catalog == null)
            {
                catalog = ScriptableObject.CreateInstance<ModularCharacterCatalog>();
                AssetDatabase.CreateAsset(catalog, ModularRigAssetImporter.CatalogAssetPath);
            }

            var maleBasePrefab = AssetDatabase.LoadAssetAtPath<GameObject>($"{ModularRigAssetImporter.PrefabsRoot}/Base_Male.prefab");
            var femaleBasePrefab = AssetDatabase.LoadAssetAtPath<GameObject>($"{ModularRigAssetImporter.PrefabsRoot}/Base_Female.prefab");
            catalog.SetBasePrefabs(maleBasePrefab, femaleBasePrefab);
            catalog.SetGarments(definitions);
            EditorUtility.SetDirty(catalog);
            AssetDatabase.SaveAssets();

            var summary = $"Imported {definitions.Count} modular garment/hair definitions into ModularCharacterCatalog.";
            Debug.Log("[ModularGarmentManifestImporter] " + summary);
            return summary;
        }

        private static void ConfigureAllGarmentModelsAndTextures()
        {
            var texGuids = AssetDatabase.FindAssets("t:Texture2D", new[] { ModularRigAssetImporter.TexturesRoot });
            for (var i = 0; i < texGuids.Length; i++)
            {
                var path = AssetDatabase.GUIDToAssetPath(texGuids[i]);
                if (!path.EndsWith("_Normal.png", StringComparison.OrdinalIgnoreCase)) continue;
                var imp = AssetImporter.GetAtPath(path) as TextureImporter;
                if (imp == null || imp.textureType == TextureImporterType.NormalMap) continue;
                imp.textureType = TextureImporterType.NormalMap;
                imp.SaveAndReimport();
            }

            var modelGuids = AssetDatabase.FindAssets("t:Model", new[] { ModularRigAssetImporter.GarmentsModelsRoot });
            for (var i = 0; i < modelGuids.Length; i++)
            {
                var path = AssetDatabase.GUIDToAssetPath(modelGuids[i]);
                var imp = AssetImporter.GetAtPath(path) as ModelImporter;
                if (imp == null) continue;
                if (imp.animationType == ModelImporterAnimationType.Generic &&
                    imp.avatarSetup == ModelImporterAvatarSetup.NoAvatar &&
                    !imp.importAnimation &&
                    imp.importBlendShapes &&
                    imp.materialImportMode == ModelImporterMaterialImportMode.None)
                {
                    continue;
                }

                imp.animationType = ModelImporterAnimationType.Generic;
                imp.avatarSetup = ModelImporterAvatarSetup.NoAvatar;
                imp.importAnimation = false;
                imp.importBlendShapes = true;
                imp.materialImportMode = ModelImporterMaterialImportMode.None;
                imp.isReadable = false;
                imp.SaveAndReimport();
            }
        }

        private static ModularGarmentDefinition CreateOrUpdateDefinition(ManifestEntry entry, Shader shader)
        {
            var mat = CreateOrUpdateMaterial(entry, shader);
            var maleFbx = !string.IsNullOrEmpty(entry.maleFbx)
                ? AssetDatabase.LoadAssetAtPath<GameObject>($"{ModularRigAssetImporter.GarmentsModelsRoot}/{entry.maleFbx}")
                : null;
            var femaleFbx = !string.IsNullOrEmpty(entry.femaleFbx)
                ? AssetDatabase.LoadAssetAtPath<GameObject>($"{ModularRigAssetImporter.GarmentsModelsRoot}/{entry.femaleFbx}")
                : null;

            if (maleFbx == null && femaleFbx == null) return null;

            var assetPath = $"{ModularRigAssetImporter.GarmentsDataRoot}/Garment_{entry.id}.asset";
            var def = AssetDatabase.LoadAssetAtPath<ModularGarmentDefinition>(assetPath);
            if (def == null)
            {
                def = ScriptableObject.CreateInstance<ModularGarmentDefinition>();
                AssetDatabase.CreateAsset(def, assetPath);
            }

            var slot = ParseEnum(entry.slot, ModularWardrobeSlot.Chest);
            var hideZones = ParseEnum(entry.hideBodyZones, BodyHideZone.None);
            var hideOnSever = ParseEnum(entry.hideWhenSevered, DismemberZone.None);
            var defaultTint = (slot == ModularWardrobeSlot.Hair || slot == ModularWardrobeSlot.Beard)
                ? new Color(0.28f, 0.19f, 0.12f, 1f)
                : Color.white;

            def.Configure(
                entry.id, slot, maleFbx, femaleFbx,
                hideZones, hideOnSever, entry.attachToSeveredHead,
                mat, defaultTint);
            EditorUtility.SetDirty(def);
            return def;
        }

        private static Material CreateOrUpdateMaterial(ManifestEntry entry, Shader shader)
        {
            var matPath = $"{ModularRigAssetImporter.MaterialsRoot}/Mat_{entry.id}.mat";
            var mat = AssetDatabase.LoadAssetAtPath<Material>(matPath);
            if (mat == null)
            {
                mat = new Material(shader);
                AssetDatabase.CreateAsset(mat, matPath);
            }
            else if (mat.shader != shader)
            {
                mat.shader = shader;
            }

            if (!string.IsNullOrEmpty(entry.albedoTex))
            {
                var alb = AssetDatabase.LoadAssetAtPath<Texture2D>($"{ModularRigAssetImporter.TexturesRoot}/{entry.albedoTex}");
                if (alb != null) mat.SetTexture("_BaseMap", alb);
            }

            if (!string.IsNullOrEmpty(entry.normalTex))
            {
                var nrm = AssetDatabase.LoadAssetAtPath<Texture2D>($"{ModularRigAssetImporter.TexturesRoot}/{entry.normalTex}");
                if (nrm != null) mat.SetTexture("_BumpMap", nrm);
            }

            var isHairOrBeard = entry.slot == "Hair" || entry.slot == "Beard";
            mat.SetColor("_BaseColor", Color.white);
            mat.SetFloat("_UseBodyHide", 0f);
            mat.SetFloat("_Smoothness", entry.slot == "Hair" ? 0.35f : 0.22f);
            mat.SetFloat("_SeverEdgeBlood", 0.9f);
            mat.SetFloat("_AlphaClip", entry.alphaClip ? 1f : 0f);
            mat.SetFloat("_Cutoff", entry.alphaCutoff > 0f ? entry.alphaCutoff : 0.18f);
            mat.SetFloat("_Cull", (isHairOrBeard || entry.alphaClip) ? 0f : 2f);
            EditorUtility.SetDirty(mat);
            return mat;
        }

        private static T ParseEnum<T>(string raw, T fallback) where T : struct, Enum
        {
            if (string.IsNullOrWhiteSpace(raw)) return fallback;
            return Enum.TryParse(raw.Trim(), true, out T parsed) ? parsed : fallback;
        }
    }
}
