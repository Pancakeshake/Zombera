// EnviroConfigSaveGuard.cs
//
// WHY: every world build rewrites the gitignored asset
// 'Assets/03_ThirdParty/Enviro 3 - Sky and Weather/Profiles/Configurations/Default Enviro Configuration 3_3_2.asset'.
// In edit mode EnviroManager binds Fog = configuration.fogModule (EnviroManagerBase.cs:484), the
// persistent sub-asset, and [ExecuteInEditMode] EnviroVolumetricFogLight.OnEnable AddLight()s itself
// into that module's fogLights list (EnviroFogModule.cs:127). When the build DestroyImmediate()s Enviro
// instances the light's removal is skipped, leaving Unity-null entries that the build's
// AssetDatabase.SaveAssets then writes, so the list grows by 8 entries per build (687 -> 695).
//
// This hook purges those dead entries in the same save pass, just before the asset is serialized.
// It never adds a path, never marks anything dirty, never saves anything and always returns the input
// array unchanged, so it cannot change what the save does beyond dropping entries that are already dead.

using System;
using System.Collections;
using System.Reflection;
using UnityEditor;
using UnityEngine;
using Zombera.World.Enviro;

namespace Zombera.Editor
{
    /// <summary>
    /// Purges dead (Unity-null) Enviro <c>fogLights</c> entries immediately before a save.
    /// </summary>
    internal sealed class EnviroConfigSaveGuard : AssetModificationProcessor
    {
        private const string LogPrefix = "[EnviroConfigSaveGuard]";
        private const BindingFlags FieldFlags =
            BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;

        private static FieldInfo _fogModuleField;
        private static FieldInfo _fogLightsField;

        /// <summary>
        /// Unity's pre-save hook. Reflection is used because this assembly does not reference the
        /// Enviro runtime assembly, and only the one asset this guard owns is touched.
        /// </summary>
        public static string[] OnWillSaveAssets(string[] paths)
        {
            try
            {
                if (!ContainsDefaultConfig(paths))
                    return paths;

                PurgeDeadFogLights();
            }
            catch (Exception exception)
            {
                // A save must never be blocked, so report once and let Unity complete it untouched.
                Debug.LogWarning($"{LogPrefix} skipped purge: {exception.Message}");
            }

            return paths;
        }

        private static bool ContainsDefaultConfig(string[] paths)
        {
            if (paths == null)
                return false;

            for (var i = 0; i < paths.Length; i++)
            {
                var path = paths[i];
                if (string.IsNullOrEmpty(path))
                    continue;

                // Accept both separators: a caller may hand us a Windows-form path.
                if (string.Equals(path.Replace('\\', '/'), EnviroFogLightPurge.DefaultConfigPath,
                        StringComparison.Ordinal))
                    return true;
            }

            return false;
        }

        private static void PurgeDeadFogLights()
        {
            var config = AssetDatabase.LoadMainAssetAtPath(EnviroFogLightPurge.DefaultConfigPath);
            if (config == null)
                return;

            var fogModule = ReadField(config, ref _fogModuleField, "fogModule");
            if (fogModule == null)
                return;

            if (ReadField(fogModule, ref _fogLightsField, "fogLights") is not IList fogLights)
                return;

            var removed = EnviroFogLightPurge.RemoveDead(fogLights, IsDead);
            if (removed == 0)
                return;

            Debug.Log(
                $"{LogPrefix} purged {removed} dead fogLights entries from " +
                $"{EnviroFogLightPurge.DefaultConfigPath} (live kept: {fogLights.Count})");
        }

        private static object ReadField(object target, ref FieldInfo cached, string name)
        {
            if (cached == null)
                cached = target.GetType().GetField(name, FieldFlags);

            return cached?.GetValue(target);
        }

        private static bool IsDead(object value) =>
            value is UnityEngine.Object unityObject ? unityObject == null : value == null;
    }
}
