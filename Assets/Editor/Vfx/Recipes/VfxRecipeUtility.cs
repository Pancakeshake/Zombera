using System;
using System.Collections.Generic;
using System.IO;
using UnityEditor;
using UnityEngine;
using Zombera.Vfx;
using Zombera.Vfx.Runtime;

namespace Zombera.Vfx.Editor
{
    /// <summary>Outcome of a Generate run: ok plus every failed check (never a silent success).</summary>
    [Serializable]
    public sealed class VfxGenerationResult
    {
        public bool ok;
        public string error;
        public string[] failedChecks;
    }

    /// <summary>Menu entry that regenerates every in-house effect, provider and settings asset in place.</summary>
    public static class VfxRecipeUtility
    {
        public const string GeneratedRoot = "Assets/01_Game/00_Framework/Vfx/Generated";
        public const string TextureRoot = GeneratedRoot + "/Textures";
        public const string MaterialRoot = GeneratedRoot + "/Materials";
        public const string PrefabRoot = GeneratedRoot + "/Prefabs";
        public const string DefinitionRoot = GeneratedRoot + "/Definitions";
        public const string SettingsPath = GeneratedRoot + "/Resources/VfxSettings.asset";
        public const string ProviderPath = GeneratedRoot + "/InHouseProvider.asset";

        private static readonly string[] RequiredKeys = { "impact.bullet.concrete", "impact.bullet.metal" };

        [MenuItem("Zombera/VFX/Generate In-House")]
        private static void GenerateInHouseMenu() => GenerateInHouse();

        public static VfxGenerationResult GenerateInHouse()
        {
            if (EditorApplication.isCompiling || EditorApplication.isUpdating)
            {
                return Failure("Editor is compiling or updating; wait for status=ready and retry.");
            }

            var failures = new List<string>();
            EnsureFolders();
            var dust = DustPuffRecipe.Generate();
            var spark = SparkBurstRecipe.Generate();
            var decalMaterial = DecalAtlasRecipe.Generate();
            CreateProviderAndSettings(dust, spark, decalMaterial);
            VerifyGenerated(decalMaterial, failures);

            var result = new VfxGenerationResult
            {
                ok = failures.Count == 0,
                error = failures.Count == 0 ? null : failures[0],
                failedChecks = failures.ToArray()
            };
            if (result.ok) Debug.Log("[Vfx] In-house recipes regenerated and verified.");
            else Debug.LogError("[Vfx] In-house generation verification failed: " + Describe(failures));
            return result;
        }

        public static void EnsureFolders()
        {
            EnsureFolder(GeneratedRoot);
            EnsureFolder(TextureRoot);
            EnsureFolder(MaterialRoot);
            EnsureFolder(PrefabRoot);
            EnsureFolder(DefinitionRoot);
            EnsureFolder(GeneratedRoot + "/Resources");
        }

        public static void EnsureFolder(string assetFolder)
        {
            var parts = assetFolder.Split('/');
            var current = parts[0];
            for (var i = 1; i < parts.Length; i++)
            {
                var next = current + "/" + parts[i];
                if (!AssetDatabase.IsValidFolder(next)) AssetDatabase.CreateFolder(current, parts[i]);
                current = next;
            }
        }

        public static string AbsolutePath(string assetPath)
        {
            var projectRoot = Directory.GetParent(Application.dataPath).FullName;
            return Path.Combine(projectRoot, assetPath.Replace('/', Path.DirectorySeparatorChar));
        }

        public static Texture2D CreateTexture(string assetPath, int width, int height, Color[] pixels)
        {
            var texture = new Texture2D(width, height, TextureFormat.RGBA32, false);
            texture.SetPixels(pixels);
            texture.Apply(false, false);
            var bytes = texture.EncodeToPNG();
            UnityEngine.Object.DestroyImmediate(texture);

            var absolute = AbsolutePath(assetPath);
            Directory.CreateDirectory(Path.GetDirectoryName(absolute));
            File.WriteAllBytes(absolute, bytes);
            AssetDatabase.ImportAsset(assetPath, ImportAssetOptions.ForceUpdate);

            var importer = AssetImporter.GetAtPath(assetPath) as TextureImporter;
            if (importer != null)
            {
                importer.textureType = TextureImporterType.Default;
                importer.alphaIsTransparency = true;
                importer.mipmapEnabled = true;
                importer.wrapMode = TextureWrapMode.Clamp;
                importer.SaveAndReimport();
            }

            return AssetDatabase.LoadAssetAtPath<Texture2D>(assetPath);
        }

        public static Material CreateOrUpdateMaterial(
            string assetPath,
            string shaderName,
            Texture2D texture,
            Color tint,
            Action<Material> configure = null)
        {
            var shader = Shader.Find(shaderName);
            if (shader == null)
            {
                Debug.LogWarning("[Vfx] Missing shader " + shaderName);
                return null;
            }

            var material = AssetDatabase.LoadAssetAtPath<Material>(assetPath);
            var isNew = material == null;
            if (isNew) material = new Material(shader);

            material.shader = shader;
            if (material.HasProperty("_BaseMap")) material.SetTexture("_BaseMap", texture);
            if (material.HasProperty("_BaseColor")) material.SetColor("_BaseColor", tint);
            if (material.HasProperty("_Color")) material.SetColor("_Color", tint);
            if (configure != null) configure(material);

            if (isNew) AssetDatabase.CreateAsset(material, assetPath);
            else EditorUtility.SetDirty(material);
            AssetDatabase.SaveAssetIfDirty(material);
            return material;
        }

        public static GameObject CreateParticlePrefab(
            string prefabPath,
            string objectName,
            Material material,
            Color startColor,
            float lifetime,
            float speed,
            float size,
            int burst)
        {
            var root = new GameObject(objectName);
            var system = root.AddComponent<ParticleSystem>();
            var main = system.main;
            main.duration = lifetime;
            main.loop = false;
            main.startLifetime = lifetime;
            main.startSpeed = speed;
            main.startSize = size;
            main.startColor = startColor;
            main.maxParticles = 64;
            main.simulationSpace = ParticleSystemSimulationSpace.World;

            var emission = system.emission;
            emission.rateOverTime = 0f;
            emission.SetBursts(new[] { new ParticleSystem.Burst(0f, (short)burst) });

            var shape = system.shape;
            shape.shapeType = ParticleSystemShapeType.Sphere;
            shape.radius = 0.08f;

            var renderer = root.GetComponent<ParticleSystemRenderer>();
            renderer.renderMode = ParticleSystemRenderMode.Billboard;
            renderer.sharedMaterial = material;

            var prefab = PrefabUtility.SaveAsPrefabAsset(root, prefabPath);
            UnityEngine.Object.DestroyImmediate(root);
            return prefab;
        }

        public static VfxEffectDefinition CreateOrUpdateDefinition(
            string assetPath,
            string keyId,
            GameObject near,
            GameObject mid,
            GameObject far,
            VfxCategory category,
            OverdrawClass overdraw,
            int prewarm,
            int max)
        {
            var definition = AssetDatabase.LoadAssetAtPath<VfxEffectDefinition>(assetPath);
            var isNew = definition == null;
            if (isNew) definition = ScriptableObject.CreateInstance<VfxEffectDefinition>();
            ApplyDefinition(definition, keyId, near, mid, far, category, overdraw, prewarm, max);

            if (isNew) AssetDatabase.CreateAsset(definition, assetPath);
            else EditorUtility.SetDirty(definition);
            AssetDatabase.SaveAssetIfDirty(definition);
            return definition;
        }

        private static void ApplyDefinition(
            VfxEffectDefinition definition,
            string keyId,
            GameObject near,
            GameObject mid,
            GameObject far,
            VfxCategory category,
            OverdrawClass overdraw,
            int prewarm,
            int max)
        {
            var serialized = new SerializedObject(definition);
            serialized.FindProperty("keyId").stringValue = keyId;
            serialized.FindProperty("nearPrefab").objectReferenceValue = near;
            serialized.FindProperty("midPrefab").objectReferenceValue = mid;
            serialized.FindProperty("farPrefab").objectReferenceValue = far;
            serialized.FindProperty("category").enumValueIndex = (int)category;
            serialized.FindProperty("overdraw").enumValueIndex = (int)overdraw;
            serialized.FindProperty("prewarm").intValue = prewarm;
            serialized.FindProperty("max").intValue = max;
            serialized.FindProperty("nearDistance").floatValue = VfxLodPolicy.DefaultNearDistance;
            serialized.FindProperty("midDistance").floatValue = VfxLodPolicy.DefaultMidDistance;
            serialized.FindProperty("farDistance").floatValue = VfxLodPolicy.DefaultFarDistance;
            serialized.ApplyModifiedPropertiesWithoutUndo();
        }

        private static InHouseProvider CreateProviderAndSettings(
            VfxEffectDefinition dust,
            VfxEffectDefinition spark,
            Material decalMaterial)
        {
            var provider = AssetDatabase.LoadAssetAtPath<InHouseProvider>(ProviderPath);
            var providerIsNew = provider == null;
            if (providerIsNew) provider = ScriptableObject.CreateInstance<InHouseProvider>();
            ApplyProvider(provider, dust, spark);
            if (providerIsNew) AssetDatabase.CreateAsset(provider, ProviderPath);
            else EditorUtility.SetDirty(provider);
            AssetDatabase.SaveAssetIfDirty(provider);

            var settings = AssetDatabase.LoadAssetAtPath<VfxSettings>(SettingsPath);
            var settingsIsNew = settings == null;
            if (settingsIsNew) settings = ScriptableObject.CreateInstance<VfxSettings>();
            ApplySettings(settings, provider, decalMaterial, dust, spark);
            if (settingsIsNew) AssetDatabase.CreateAsset(settings, SettingsPath);
            else EditorUtility.SetDirty(settings);
            AssetDatabase.SaveAssetIfDirty(settings);
            return provider;
        }

        private static void ApplyProvider(
            InHouseProvider provider,
            VfxEffectDefinition dust,
            VfxEffectDefinition spark)
        {
            var definitions = new List<VfxEffectDefinition>(2);
            if (dust != null) definitions.Add(dust);
            if (spark != null) definitions.Add(spark);

            var serialized = new SerializedObject(provider);
            serialized.FindProperty("providerId").stringValue = "InHouse";
            var array = serialized.FindProperty("definitions");
            array.arraySize = definitions.Count;
            for (var i = 0; i < definitions.Count; i++)
            {
                array.GetArrayElementAtIndex(i).objectReferenceValue = definitions[i];
            }

            serialized.FindProperty("fallback").objectReferenceValue = dust;
            serialized.ApplyModifiedPropertiesWithoutUndo();
        }

        private static void ApplySettings(
            VfxSettings settings,
            InHouseProvider provider,
            Material decalMaterial,
            VfxEffectDefinition dust,
            VfxEffectDefinition spark)
        {
            var serialized = new SerializedObject(settings);
            var providers = serialized.FindProperty("providers");
            providers.arraySize = 1;
            providers.GetArrayElementAtIndex(0).objectReferenceValue = provider;
            serialized.FindProperty("decalMaterial").objectReferenceValue = decalMaterial;
            serialized.FindProperty("maxLights").intValue = 6;
            serialized.FindProperty("globalOverdrawCap").floatValue = 1.5f;
            serialized.FindProperty("globalActiveCap").intValue = 64;
            serialized.FindProperty("handleCapacity").intValue = 128;
            WriteImpactRows(serialized, dust, spark);
            serialized.ApplyModifiedPropertiesWithoutUndo();
        }

        private static void WriteImpactRows(SerializedObject serialized, VfxEffectDefinition dust, VfxEffectDefinition spark)
        {
            var rows = serialized.FindProperty("impactRows");
            rows.arraySize = 15 * 4;
            var index = 0;
            for (var surfaceIndex = 0; surfaceIndex < 15; surfaceIndex++)
            {
                var surface = (SurfaceKind)surfaceIndex;
                var effect = EffectFor(surface, dust, spark);
                var decal = DecalFor(surface);
                var cue = SurfaceCue(surface);

                SetRow(rows.GetArrayElementAtIndex(index++), surface, ImpactClass.Bullet, effect, decal, cue);
                SetRow(rows.GetArrayElementAtIndex(index++), surface, ImpactClass.Pellet, effect, decal, cue);
                SetRow(rows.GetArrayElementAtIndex(index++), surface, ImpactClass.Blocked, effect, string.Empty, "Melee.Block");
                SetRow(rows.GetArrayElementAtIndex(index++), surface, ImpactClass.Parried, effect, string.Empty, "Melee.Parry");
            }
        }

        private static void VerifyGenerated(
            Material decalMaterial,
            List<string> failures)
        {
            var dust = Reload<VfxEffectDefinition>(DefinitionRoot + "/DustPuff.asset", failures);
            var spark = Reload<VfxEffectDefinition>(DefinitionRoot + "/SparkBurst.asset", failures);
            VerifyDefinition("DustPuff", RequiredKeys[0], dust, failures);
            VerifyDefinition("SparkBurst", RequiredKeys[1], spark, failures);

            var reloadedProvider = Reload<InHouseProvider>(ProviderPath, failures);
            VerifyProvider(reloadedProvider, failures);

            var settings = Reload<VfxSettings>(SettingsPath, failures);
            VerifySettings(settings, reloadedProvider, decalMaterial, failures);
        }

        private static T Reload<T>(string assetPath, List<string> failures) where T : UnityEngine.Object
        {
            AssetDatabase.ImportAsset(
                assetPath,
                ImportAssetOptions.ForceUpdate | ImportAssetOptions.ForceSynchronousImport);
            var asset = AssetDatabase.LoadAssetAtPath<T>(assetPath);
            if (asset == null) failures.Add("missing asset: " + assetPath);
            return asset;
        }

        private static void VerifyDefinition(
            string label,
            string expectedKey,
            VfxEffectDefinition definition,
            List<string> failures)
        {
            if (definition == null) return;
            if (definition.KeyId != expectedKey)
            {
                failures.Add(label + ": keyId '" + definition.KeyId + "' (expected '" + expectedKey + "')");
            }

            if (definition.NearPrefab == null) failures.Add(label + ": nearPrefab is null");
            if (definition.MidPrefab == null) failures.Add(label + ": midPrefab is null");
            if (definition.FarPrefab == null) failures.Add(label + ": farPrefab is null");
        }

        private static void VerifyProvider(InHouseProvider provider, List<string> failures)
        {
            if (provider == null) return;
            var definitions = provider.Definitions;
            if (definitions == null || definitions.Length != 2)
            {
                failures.Add("provider: expected 2 definitions, found " + (definitions == null ? 0 : definitions.Length));
                return;
            }

            if (!ContainsKey(definitions, RequiredKeys[0])) failures.Add("provider: missing " + RequiredKeys[0]);
            if (!ContainsKey(definitions, RequiredKeys[1])) failures.Add("provider: missing " + RequiredKeys[1]);
        }

        private static void VerifySettings(
            VfxSettings settings,
            InHouseProvider provider,
            Material decalMaterial,
            List<string> failures)
        {
            if (settings == null) return;
            var assets = settings.ProviderAssets;
            var providerListed = false;
            if (assets != null)
            {
                for (var i = 0; i < assets.Length; i++)
                {
                    if (assets[i] == provider)
                    {
                        providerListed = true;
                        break;
                    }
                }
            }

            if (!providerListed) failures.Add("settings: provider is not listed");
            if (settings.DecalMaterial == null) failures.Add("settings: decalMaterial is null");
            else if (decalMaterial != null && settings.DecalMaterial != decalMaterial)
            {
                failures.Add("settings: decalMaterial is not the generated material");
            }
        }

        private static bool ContainsKey(VfxEffectDefinition[] definitions, string keyId)
        {
            for (var i = 0; i < definitions.Length; i++)
            {
                if (definitions[i] != null && definitions[i].KeyId == keyId) return true;
            }

            return false;
        }

        private static string EffectFor(SurfaceKind surface, VfxEffectDefinition dust, VfxEffectDefinition spark)
        {
            var useSpark = surface == SurfaceKind.Metal || surface == SurfaceKind.Glass;
            var definition = useSpark ? spark : dust;
            if (definition != null) return definition.KeyId;
            return useSpark ? "impact.bullet.metal" : "impact.bullet.concrete";
        }

        private static string SurfaceCue(SurfaceKind surface)
        {
            switch (surface)
            {
                case SurfaceKind.Brick: return "Bullet.ImpactBrick";
                case SurfaceKind.Plaster: return "Bullet.ImpactPlaster";
                case SurfaceKind.Metal: return "Bullet.ImpactMetal";
                case SurfaceKind.Wood: return "Bullet.ImpactWood";
                case SurfaceKind.Dirt: return "Bullet.ImpactDirt";
                case SurfaceKind.Grass: return "Bullet.ImpactGrass";
                case SurfaceKind.Sand: return "Bullet.ImpactSand";
                case SurfaceKind.Water: return "Bullet.ImpactWater";
                case SurfaceKind.Glass: return "Bullet.ImpactGlass";
                case SurfaceKind.Flesh:
                case SurfaceKind.Zombie: return "Bullet.ImpactFlesh";
                case SurfaceKind.Mud: return "Bullet.ImpactMud";
                case SurfaceKind.Snow: return "Bullet.ImpactSnow";
                default: return "Bullet.ImpactConcrete";
            }
        }

        private static string DecalFor(SurfaceKind surface)
        {
            switch (surface)
            {
                case SurfaceKind.Metal: return "decal.hole.metal";
                case SurfaceKind.Wood: return "decal.hole.wood";
                case SurfaceKind.Glass: return "decal.hole.glass";
                case SurfaceKind.Dirt:
                case SurfaceKind.Grass:
                case SurfaceKind.Sand:
                case SurfaceKind.Mud:
                case SurfaceKind.Snow: return "decal.hole.ground";
                case SurfaceKind.Flesh:
                case SurfaceKind.Zombie: return "decal.blood";
                case SurfaceKind.Water: return string.Empty;
                default: return "decal.hole.concrete";
            }
        }

        private static void SetRow(
            SerializedProperty row,
            SurfaceKind surface,
            ImpactClass impactClass,
            string effectKey,
            string decalKey,
            string cue)
        {
            row.FindPropertyRelative("Surface").enumValueIndex = (int)surface;
            row.FindPropertyRelative("Class").enumValueIndex = (int)impactClass;
            row.FindPropertyRelative("EffectKey").stringValue = effectKey;
            row.FindPropertyRelative("DecalKey").stringValue = decalKey;
            row.FindPropertyRelative("SfxCue").stringValue = cue;
            row.FindPropertyRelative("Scale").floatValue = 1f;
        }

        private static VfxGenerationResult Failure(string error)
        {
            return new VfxGenerationResult { ok = false, error = error, failedChecks = new[] { error } };
        }

        private static string Describe(IEnumerable<string> values) => string.Join("; ", values);
    }
}
