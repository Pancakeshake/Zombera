#if UNITY_EDITOR
// RuntimeResourcesBake.cs
// Copies the AUTHORING ScriptableObjects into the paths the RUNTIME asks Resources.Load for.
//
// WHY THIS EXISTS, AND WHY IT IS PART OF THE BUILD. Assets/Resources was EMPTY in this working copy, while the
// runtime loads a dozen configs from it. Resources.Load cannot see Assets/02_Shared/ScriptableObjects, so every one of
// those loads returned null in a built player and nothing said so. What that looked like: a development build that
// loaded, rendered terrain, HUD and squadmates at a healthy frame rate, and showed an EMPTY FIELD - because the
// building materializer had no archetype resolver, and the resolver it would have used had no catalog to read.
//
// The fix has two halves and this is the second: WorldBuilderStackBootstrap now provisions the runtime resolver, and
// this puts the catalog (and the rest of the runtime content) where the resolver can find it. Doing it inside the build
// job rather than by hand is the point - a hand-copied asset is a fix that the next person cannot reproduce, and the
// failure mode is silent.
//
// IT COPIES RATHER THAN MOVES. The authoring assets are what the editor tools edit
// (StreamedCityProxySwapTool, CityAreaRuntimeConfigBakeTool), so moving them would change where they are authored.
// The Resources copies are regenerated from them on every build and should never be hand-edited.

using System.Collections.Generic;
using System.IO;
using System.Text;
using UnityEditor;
using UnityEngine;
using Zombera.World.City;

namespace Zombera.Editor.Build
{
    /// <summary>Mirrors authoring ScriptableObjects into the <c>Assets/Resources</c> paths the runtime loads.</summary>
    public static class RuntimeResourcesBake
    {
        private const string ResourcesRoot = "Assets/Resources";
        private const string CatalogResourcesPath = "Assets/Resources/World/StreamedCityCatalog.asset";

        /// <summary>
        ///     Whole folders the runtime loads with <c>Resources.LoadAll</c>. Same reasoning as <see cref="Mappings" />,
        ///     but for content rather than configs: the loading screen's slideshow is 10 PNGs under
        ///     <c>Assets/02_Shared/Art/Title_LoadingImages</c>, and in a player it loads them from
        ///     <c>Resources/Art/Title_LoadingImages</c> while the editor silently finds them through the AssetDatabase.
        ///     Without this the loading screen falls back to a black background in every build.
        /// </summary>
        private static readonly Mapping[] FolderMappings =
        {
            new()
            {
                ResourcesPath = "Art/Title_LoadingImages",
                Source = "Assets/02_Shared/Art/Title_LoadingImages"
            }
        };

        private sealed class Mapping
        {
            public string ResourcesPath;
            public string Source;
            public string AlternateSource;
        }

        /// <summary>
        ///     Every entry is a <c>Resources.Load&lt;T&gt;("...")</c> in runtime code, paired with where that asset is
        ///     actually authored. An entry with no source on disk is reported rather than skipped silently.
        /// </summary>
        /// <remarks>
        ///     <c>World/StreamedCityCatalog</c> IS DELIBERATELY ABSENT. It is not authored anywhere and copied here; it
        ///     is GENERATED in place by <c>StreamedCityBuilderQuickTool.RebuildStreamedCityCatalogMenu</c> from
        ///     <c>Assets/02_Shared/Prefabs/Building/Buildings_Modular_Complete</c>, and that is what <see cref="Bake" />
        ///     calls. Copying the similarly-named <c>02_Shared/ScriptableObjects/StreamedCityCatalog.asset</c> instead
        ///     would have been a silent DOWNGRADE: measured, the generated one holds 26 entries and the older
        ///     hand-kept copy holds 17.
        /// </remarks>
        private static readonly Mapping[] Mappings =
        {
            new()
            {
                ResourcesPath = "RoadNetworkSettings",
                Source = "Assets/02_Shared/ScriptableObjects/World/City/CItygen/RoadNetworkSettings.asset"
            },
            new()
            {
                ResourcesPath = "World/CityStreetscapeConfig",
                Source = "Assets/02_Shared/ScriptableObjects/World/City/CItygen/CityStreetscapeConfig.asset"
            },
            new()
            {
                ResourcesPath = "World/CityAreaRuntimeConfig",
                Source = "Assets/02_Shared/ScriptableObjects/World/City/CityAreaRuntimeConfig.asset",
                AlternateSource = "Assets/02_Shared/ScriptableObjects/CityAreaRuntimeConfig.asset"
            },
            new()
            {
                ResourcesPath = "Zombera/CharacterPortraitCatalog",
                Source = "Assets/02_Shared/ScriptableObjects/CharacterPortraitCatalog.asset"
            },
            new()
            {
                ResourcesPath = "CharacterAppearanceCatalog",
                Source = "Assets/02_Shared/ScriptableObjects/CharacterAppearanceCatalog.asset"
            },
            new()
            {
                ResourcesPath = "CraftingRecipeRegistry",
                Source = "Assets/02_Shared/ScriptableObjects/CraftingRecipeRegistry.asset"
            },
            new()
            {
                ResourcesPath = "FactionDefinitionRegistry",
                Source = "Assets/02_Shared/ScriptableObjects/FactionDefinitionRegistry.asset"
            }
        };

        [MenuItem("Tools/World/Bake \u2014 Runtime Resources (Resources/ mirror)", priority = 42)]
        private static void MenuBake()
        {
            Debug.Log("[RuntimeResourcesBake] " + Bake());
        }

        /// <summary>
        ///     Regenerates every mapping. Idempotent: each destination is deleted and copied again, so a stale mirror
        ///     can never survive a build. Returns a report naming anything that could not be baked.
        /// </summary>
        public static string Bake()
        {
            var report = new StringBuilder();
            var copied = 0;
            var unavailable = 0;

            report.AppendLine(RebuildGeneratedCatalog());

            for (var i = 0; i < Mappings.Length; i++)
            {
                var mapping = Mappings[i];
                var source = ResolveSource(mapping);
                if (source == null)
                {
                    unavailable++;
                    report.AppendLine("  NO SOURCE for Resources/" + mapping.ResourcesPath + " (looked for " +
                                      mapping.Source + ")");
                    continue;
                }

                var destination = ResourcesRoot + "/" + mapping.ResourcesPath + ".asset";
                EnsureFolderFor(destination);

                if (AssetDatabase.LoadAssetAtPath<Object>(destination) != null)
                    AssetDatabase.DeleteAsset(destination);

                if (!AssetDatabase.CopyAsset(source, destination))
                {
                    unavailable++;
                    report.AppendLine("  COPY FAILED " + source + " -> " + destination);
                    continue;
                }

                copied++;
            }

            AssetDatabase.SaveAssets();
            return "baked " + copied + " of " + Mappings.Length + " runtime resource(s) into " + ResourcesRoot +
                   "; folders " + BakeFolders() +
                   (unavailable > 0 ? "; " + unavailable + " unavailable:" : "; all sources present") +
                   (report.Length > 0 ? "\n" + report : string.Empty);
        }

        /// <summary>Mirrors each folder mapping asset by asset, since <c>CopyAsset</c> works on files, not trees.</summary>
        private static string BakeFolders()
        {
            var summary = string.Empty;
            for (var i = 0; i < FolderMappings.Length; i++)
            {
                var mapping = FolderMappings[i];
                if (!AssetDatabase.IsValidFolder(mapping.Source))
                {
                    summary += mapping.ResourcesPath + "=NO SOURCE; ";
                    continue;
                }

                var destination = ResourcesRoot + "/" + mapping.ResourcesPath;
                EnsureFolderFor(destination + "/placeholder.asset");

                var guids = AssetDatabase.FindAssets("t:Texture2D", new[] { mapping.Source });
                var count = 0;
                for (var g = 0; g < guids.Length; g++)
                {
                    var sourcePath = AssetDatabase.GUIDToAssetPath(guids[g]);
                    if (string.IsNullOrEmpty(sourcePath)) continue;

                    var fileName = Path.GetFileName(sourcePath);
                    var targetPath = destination + "/" + fileName;
                    if (AssetDatabase.LoadAssetAtPath<Object>(targetPath) != null)
                        AssetDatabase.DeleteAsset(targetPath);

                    if (AssetDatabase.CopyAsset(sourcePath, targetPath)) count++;
                }

                summary += mapping.ResourcesPath + "=" + count + "/" + guids.Length + "; ";
            }

            return summary;
        }

        /// <summary>
        ///     Regenerates the streamed city catalog in place with the project's own builder, which reads the building
        ///     prefab folder. This is the one runtime resource that is generated rather than copied, and it is the one
        ///     whose absence stopped a built player rendering any buildings at all.
        /// </summary>
        /// <remarks>
        ///     Invoked through its MENU PATH rather than as a method call, because the tool lives in
        ///     <c>Zombera.Editor</c> while this file is in <c>Zombera.World.City.Editor</c> -
        ///     <c>Assets/Editor/CityPipeline/</c> carries its own asmdef - and <c>Zombera.Editor</c> already references
        ///     <c>Zombera.World.City.Editor</c>, so the direct reference would be circular. <c>ExecuteMenuItem</c> is a
        ///     public editor API and has the pleasant property that it can only run something a human could also click.
        /// </remarks>
        private const string CatalogRebuildMenuPath = "Tools/World/City/Rebuild Streamed City Catalog";

        private static string RebuildGeneratedCatalog()
        {
            if (!EditorApplication.ExecuteMenuItem(CatalogRebuildMenuPath))
                return "  CATALOG REBUILD unavailable - menu '" + CatalogRebuildMenuPath + "' was not found";

            var catalog = AssetDatabase.LoadAssetAtPath<StreamedCityCatalog>(CatalogResourcesPath);
            if (catalog == null)
                return "  CATALOG MISSING after rebuild at " + CatalogResourcesPath;

            return "  regenerated " + CatalogResourcesPath + " entries=" + catalog.Entries.Count;
        }

        private static string ResolveSource(Mapping mapping)
        {
            if (AssetDatabase.LoadAssetAtPath<Object>(mapping.Source) != null)
                return mapping.Source;

            if (!string.IsNullOrEmpty(mapping.AlternateSource) &&
                AssetDatabase.LoadAssetAtPath<Object>(mapping.AlternateSource) != null)
                return mapping.AlternateSource;

            return null;
        }

        /// <summary>Creates the folder chain for an asset path. <c>AssetDatabase</c> creates one level at a time.</summary>
        private static void EnsureFolderFor(string assetPath)
        {
            var folder = Path.GetDirectoryName(assetPath)?.Replace('\\', '/');
            if (string.IsNullOrEmpty(folder) || AssetDatabase.IsValidFolder(folder)) return;

            var parts = folder.Split('/');
            var current = parts[0];
            for (var i = 1; i < parts.Length; i++)
            {
                var next = current + "/" + parts[i];
                if (!AssetDatabase.IsValidFolder(next))
                    AssetDatabase.CreateFolder(current, parts[i]);
                current = next;
            }
        }
    }
}
#endif
