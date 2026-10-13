#if UNITY_EDITOR
// AmbientOcclusionSetupTool.cs
//
// WHY THIS EXISTS
// URP implements Ambient Occlusion as a ScriptableRendererFeature on the RENDERER DATA asset, not as a
// Volume override - URP 17 ships no ScreenSpaceAmbientOcclusion VolumeComponent at all (only the
// ScreenSpaceAmbientOcclusion renderer feature and its resources). Both renderer assets in this project
// had none, so the project rendered with NO ambient occlusion anywhere. Every 90-degree joint in a
// kit-bashed building was therefore lit perfectly flat, which is the single biggest reason modular
// buildings read as flat cardboard boxes instead of solid geometry.
//
// WHY THIS IS NOT A HAND EDIT OF THE .asset
// Renderer features are stored TWICE: once as a reference in m_RendererFeatures, and once as a parallel
// m_RendererFeatureMap of sub-asset localIds. URP's own ValidateRendererFeatures treats a size mismatch
// as "map missing" and re-maps the list by matching leftover sub-assets - so a hand edit that grows one
// list and not the other risks silently REWIRING the feature list of the asset that renders the whole
// game. This tool goes through SerializedObject exactly the way URP's own
// ScriptableRendererDataEditor.AddComponent does, so both lists and the map stay consistent.
//
// ScriptableRendererDataEditor.AddComponent is internal to the URP editor assembly and cannot be called
// from here, so this is a faithful reimplementation of it.

using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;
using UnityEditor;
using UnityEngine;
using UnityEngine.Rendering.Universal;

namespace Zombera.Editor
{
    /// <summary>
    /// Adds a Screen Space Ambient Occlusion renderer feature to every URP renderer data asset that
    /// lacks one. Idempotent: a renderer that already has SSAO is reported and left alone.
    /// </summary>
    public static class AmbientOcclusionSetupTool
    {
        private const string FeatureName = "Screen Space Ambient Occlusion";

        /// <summary>
        ///     Starting values, chosen for ARCHITECTURE at 3 m kit scale rather than left at the URP
        ///     defaults. The URP defaults are Radius 0.035 m and Intensity 3.0: a 3.5 cm radius cannot
        ///     reach into the corner where two 3 m wall panels meet, so the defaults are effectively
        ///     invisible on buildings while still costing a full-screen pass. Tune by eye from here.
        /// </summary>
        private static readonly KeyValuePair<string, float>[] FloatSettings =
        {
            new("Radius", 0.40f),                 // metres - reaches into kit joints; default 0.035 is far too small
            new("Intensity", 0.60f),              // default 3.0 crushes; 0.6 is a moderate start
            new("DirectLightingStrength", 0.25f), // URP default: how much AO also darkens direct light
            new("Falloff", 100f)                  // URP default
        };

        /// <summary>Enum settings by (property, enum index). Indices follow each enum's declaration order.</summary>
        private static readonly KeyValuePair<string, int>[] EnumSettings =
        {
            // AOMethodOptions { BlueNoise = 0, InterleavedGradient = 1 } - BlueNoise is the higher-quality path
            new("AOMethod", 0),
            // DepthSource { Depth = 0, DepthNormals = 1 } - DepthNormals gives noticeably better quality
            new("Source", 1),
            // NormalQuality { Low = 0, Medium = 1, High = 2 }
            new("NormalSamples", 1),
            // AOSampleOption { High = 0, Medium = 1, Low = 2 }
            new("Samples", 1),
            // BlurQualityOptions { High = 0, Medium = 1, Low = 2 }
            new("BlurQuality", 0)
        };

        private static readonly KeyValuePair<string, bool>[] BoolSettings =
        {
            new("Downsample", true),   // half-resolution AO: cheaper, and softness is not noticeable at 0.4 m radius
            new("AfterOpaque", false)  // apply before transparents (URP default)
        };

        /// <summary>
        ///     Agent entry point. QUEUED rather than inline: this touches assets and calls
        ///     AssetDatabase.SaveAssets(), which AGENTS.md section 9 keeps off the tool-call thread.
        /// </summary>
        public static string Queue()
        {
            return EditorJobQueue.TryBegin(
                "ambient-occlusion-setup",
                () =>
                {
                    var report = Run(apply: true);
                    return EditorJobResult.Success(report);
                },
                out var error)
                ? "queued"
                : "refused: " + error;
        }

        /// <summary>Report only - changes nothing.</summary>
        public static string Analyse() => Run(apply: false);

        [MenuItem("Tools/World/URP - Add Ambient Occlusion (SSAO)", priority = -498)]
        public static void FromMenu()
        {
            Debug.Log("[AmbientOcclusionSetupTool]\n" + Run(apply: true));
        }

        private static string Run(bool apply)
        {
            var builder = new StringBuilder();
            builder.AppendLine("URP Ambient Occlusion setup  (apply=" + apply + ")");
            builder.AppendLine();

            var skippedPackagePaths = new List<string>();
            var paths = FindRendererDataPaths(skippedPackagePaths);
            if (paths.Count == 0)
                return builder.AppendLine("No project-owned UniversalRendererData assets found.").ToString();

            for (var i = 0; i < skippedPackagePaths.Count; i++)
                builder.AppendLine("ignored (package-owned, not ours to edit): " + skippedPackagePaths[i]);

            builder.AppendLine();

            var changed = 0;
            var alreadyDone = 0;
            var failed = 0;

            for (var i = 0; i < paths.Count; i++)
            {
                var data = AssetDatabase.LoadAssetAtPath<UniversalRendererData>(paths[i]);
                if (data == null)
                {
                    builder.AppendLine("SKIP (not loadable): " + paths[i]);
                    continue;
                }

                builder.AppendLine("--- " + paths[i]);
                AppendFeatureList(builder, data);

                if (HasAmbientOcclusion(data))
                {
                    builder.AppendLine("    already has SSAO - left alone");
                    alreadyDone++;
                    continue;
                }

                if (!apply)
                {
                    builder.AppendLine("    WOULD add SSAO");
                    continue;
                }

                if (TryAddAmbientOcclusion(data, builder)) changed++;
                else failed++;

                builder.AppendLine();
            }

            if (apply && changed > 0)
            {
                AssetDatabase.SaveAssets();
                AssetDatabase.Refresh();
                builder.AppendLine("saved " + changed + " renderer asset(s)");
            }

            builder.AppendLine();
            builder.AppendLine("added=" + changed + " alreadyPresent=" + alreadyDone + " failed=" + failed);
            return builder.ToString();
        }

        private static List<string> FindRendererDataPaths(List<string> skippedPackagePaths)
        {
            var paths = new List<string>();
            var guids = AssetDatabase.FindAssets("t:UniversalRendererData");
            for (var i = 0; i < guids.Length; i++)
            {
                var path = AssetDatabase.GUIDToAssetPath(guids[i]);
                if (string.IsNullOrEmpty(path)) continue;

                // FindAssets returns PACKAGE assets too, and the URP package ships its own
                // Runtime/Data/UniversalRendererData.asset. Writing to a Packages/ asset is both
                // wrong (it is not ours to edit, and AGENTS.md forbids it) and would be silently
                // discarded on the next package resolve. Only project-owned renderers are eligible.
                if (!path.StartsWith("Assets/", StringComparison.OrdinalIgnoreCase))
                {
                    skippedPackagePaths.Add(path);
                    continue;
                }

                if (!paths.Contains(path)) paths.Add(path);
            }

            paths.Sort(StringComparer.OrdinalIgnoreCase);
            return paths;
        }

        private static void AppendFeatureList(StringBuilder builder, UniversalRendererData data)
        {
            var features = data.rendererFeatures;
            if (features == null || features.Count == 0)
            {
                builder.AppendLine("    features: (none)");
                return;
            }

            for (var i = 0; i < features.Count; i++)
            {
                var feature = features[i];
                builder.AppendLine("    feature[" + i + "]: " +
                                   (feature == null ? "<null>" : feature.GetType().Name));
            }
        }

        private static bool HasAmbientOcclusion(UniversalRendererData data)
        {
            var features = data.rendererFeatures;
            if (features == null) return false;

            for (var i = 0; i < features.Count; i++)
            {
                if (features[i] is ScreenSpaceAmbientOcclusion) return true;
            }

            return false;
        }

        /// <summary>
        ///     Mirrors ScriptableRendererDataEditor.AddComponent: create the sub-asset first, then grow
        ///     BOTH m_RendererFeatures and m_RendererFeatureMap through SerializedProperty, because a
        ///     serialized list must be grown before its element is assigned.
        /// </summary>
        private static bool TryAddAmbientOcclusion(UniversalRendererData data, StringBuilder builder)
        {
            var serialized = new SerializedObject(data);
            serialized.Update();

            var featuresProp = serialized.FindProperty("m_RendererFeatures");
            var mapProp = serialized.FindProperty("m_RendererFeatureMap");
            if (featuresProp == null || mapProp == null)
            {
                builder.AppendLine("    FAILED: could not find m_RendererFeatures / m_RendererFeatureMap");
                return false;
            }

            var feature = ScriptableObject.CreateInstance<ScreenSpaceAmbientOcclusion>();
            feature.name = FeatureName;

            var assetPath = AssetDatabase.GetAssetPath(data);
            AssetDatabase.AddObjectToAsset(feature, data);
            AssetDatabase.TryGetGUIDAndLocalFileIdentifier(feature, out _, out var localId);

            featuresProp.arraySize++;
            featuresProp.GetArrayElementAtIndex(featuresProp.arraySize - 1).objectReferenceValue = feature;

            mapProp.arraySize++;
            mapProp.GetArrayElementAtIndex(mapProp.arraySize - 1).longValue = localId;

            serialized.ApplyModifiedProperties();

            ApplySettings(feature);

            EditorUtility.SetDirty(data);
            EditorUtility.SetDirty(feature);

            builder.AppendLine("    ADDED SSAO (sub-asset localId=" +
                               localId.ToString(CultureInfo.InvariantCulture) + " of " + assetPath + ")");
            builder.AppendLine("    settings: radius=0.40m intensity=0.60 method=BlueNoise source=DepthNormals " +
                               "samples=Medium blur=High downsample=true");
            return true;
        }

        /// <summary>
        ///     Written through SerializedObject because ScreenSpaceAmbientOcclusionSettings and the
        ///     feature's `settings` accessor are both `internal` to the URP runtime assembly. The fields
        ///     are [SerializeField], so the serialized-property route reaches them where the typed API
        ///     cannot.
        /// </summary>
        private static void ApplySettings(ScreenSpaceAmbientOcclusion feature)
        {
            var serialized = new SerializedObject(feature);
            serialized.Update();

            var settings = serialized.FindProperty("m_Settings");
            if (settings == null)
            {
                Debug.LogWarning("[AmbientOcclusionSetupTool] m_Settings not found; leaving URP defaults.");
                return;
            }

            for (var i = 0; i < FloatSettings.Length; i++)
                SetFloat(settings, FloatSettings[i].Key, FloatSettings[i].Value);

            for (var i = 0; i < EnumSettings.Length; i++)
                SetEnumIndex(settings, EnumSettings[i].Key, EnumSettings[i].Value);

            for (var i = 0; i < BoolSettings.Length; i++)
                SetBool(settings, BoolSettings[i].Key, BoolSettings[i].Value);

            // Legacy field. Create() migrates a value > 0 into Samples, which would OVERWRITE the
            // Samples we just set - so it must stay at its sentinel.
            SetInt(settings, "SampleCount", -1);

            serialized.ApplyModifiedProperties();
        }

        private static void SetFloat(SerializedProperty parent, string name, float value)
        {
            var prop = parent.FindPropertyRelative(name);
            if (prop != null) prop.floatValue = value;
        }

        private static void SetInt(SerializedProperty parent, string name, int value)
        {
            var prop = parent.FindPropertyRelative(name);
            if (prop != null) prop.intValue = value;
        }

        private static void SetBool(SerializedProperty parent, string name, bool value)
        {
            var prop = parent.FindPropertyRelative(name);
            if (prop != null) prop.boolValue = value;
        }

        private static void SetEnumIndex(SerializedProperty parent, string name, int index)
        {
            var prop = parent.FindPropertyRelative(name);
            if (prop != null) prop.enumValueIndex = index;
        }
    }
}
#endif
