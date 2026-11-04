using System;
using System.IO;
using UnityEditor;
using UnityEngine;
using Zombera.Vfx.Runtime;

namespace Zombera.Vfx.Editor
{
    /// <summary>Asset primitives shared by every recipe. Values are set before each CreateAsset.</summary>
    public static partial class VfxRecipeUtility
    {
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
            int max,
            bool longLived = false)
        {
            var definition = AssetDatabase.LoadAssetAtPath<VfxEffectDefinition>(assetPath);
            var isNew = definition == null;
            if (isNew) definition = ScriptableObject.CreateInstance<VfxEffectDefinition>();
            ApplyDefinition(definition, keyId, near, mid, far, category, overdraw, prewarm, max, longLived);

            if (isNew) AssetDatabase.CreateAsset(definition, assetPath);
            else EditorUtility.SetDirty(definition);
            AssetDatabase.SaveAssetIfDirty(definition);
            return definition;
        }

        /// <summary>Sets the Vefects explosion variant flags; only the generated definition asset is written.</summary>
        public static void ConfigureExplosionDefinition(
            VfxEffectDefinition definition,
            bool midIsStripped,
            bool largeNearCap,
            float lightSeconds)
        {
            if (definition == null) return;

            var serialized = new SerializedObject(definition);
            serialized.FindProperty("midIsStripped").boolValue = midIsStripped;
            serialized.FindProperty("largeNearCap").boolValue = largeNearCap;
            serialized.FindProperty("lightSeconds").floatValue = lightSeconds < 0f ? 0f : lightSeconds;
            serialized.ApplyModifiedPropertiesWithoutUndo();
            EditorUtility.SetDirty(definition);
            AssetDatabase.SaveAssetIfDirty(definition);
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
            int max,
            bool longLived)
        {
            var serialized = new SerializedObject(definition);
            serialized.FindProperty("keyId").stringValue = keyId;
            serialized.FindProperty("longLived").boolValue = longLived;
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
    }
}
