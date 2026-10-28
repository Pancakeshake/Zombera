using System;
using System.Collections.Generic;
using UnityEditor;
using UnityEngine;
using Zombera.World.Crowd;

namespace Zombera.Editor.Crowd
{
    /// <summary>
    ///     Creates or refreshes <c>Assets/Resources/World/CivilianCrowdCatalog.asset</c> from every
    ///     <c>Civilian_*.prefab</c> produced by the civilian baker. The architect runs this in the
    ///     Unity slot; the runtime only ever reads the asset.
    /// </summary>
    public static class CivilianCrowdCatalogBuilder
    {
        public const string CrowdPrefabFolder = "Assets/00_Inbox/Characters/UmaCivilians/Crowd";
        public const string ResourcesFolder = "Assets/Resources";
        public const string CatalogFolder = ResourcesFolder + "/World";
        public const string CatalogPath = CatalogFolder + "/CivilianCrowdCatalog.asset";

        private const string PrefabPrefix = "Civilian_";

        [MenuItem("Tools/World/Crowd/Rebuild Civilian Crowd Catalog")]
        public static void BuildFromMenu()
        {
            Debug.Log("[CivilianCrowdCatalogBuilder] " + Build());
        }

        /// <summary>
        ///     Builds the catalog (idempotent). Returns a one-line summary so a
        ///     <c>unity command run_script</c> caller can report it. Callable from the menu item.
        /// </summary>
        public static string Build()
        {
            if (!AssetDatabase.IsValidFolder(CrowdPrefabFolder))
                return "crowd prefab folder missing: " + CrowdPrefabFolder;

            var prefabs = FindCrowdPrefabs();
            EnsureCatalogFolders();

            var catalog = AssetDatabase.LoadAssetAtPath<CivilianCrowdCatalog>(CatalogPath);
            var created = catalog == null;
            if (created)
            {
                catalog = ScriptableObject.CreateInstance<CivilianCrowdCatalog>();
                AssetDatabase.CreateAsset(catalog, CatalogPath);
            }

            catalog.SetPrefabs(prefabs.ToArray());
            EditorUtility.SetDirty(catalog);
            AssetDatabase.SaveAssets();
            AssetDatabase.Refresh();

            return (created ? "created " : "refreshed ") + CatalogPath + " with " + prefabs.Count + " prefab(s).";
        }

        private static void EnsureCatalogFolders()
        {
            if (!AssetDatabase.IsValidFolder(ResourcesFolder)) AssetDatabase.CreateFolder("Assets", "Resources");
            if (!AssetDatabase.IsValidFolder(CatalogFolder)) AssetDatabase.CreateFolder(ResourcesFolder, "World");
        }

        private static List<GameObject> FindCrowdPrefabs()
        {
            var prefabs = new List<GameObject>();
            var guids = AssetDatabase.FindAssets("t:Prefab", new[] { CrowdPrefabFolder });
            for (var i = 0; i < guids.Length; i++)
            {
                var path = AssetDatabase.GUIDToAssetPath(guids[i]);
                if (!IsCrowdPrefabPath(path)) continue;

                var prefab = AssetDatabase.LoadAssetAtPath<GameObject>(path);
                if (prefab != null) prefabs.Add(prefab);
            }

            prefabs.Sort((left, right) => string.CompareOrdinal(left.name, right.name));
            return prefabs;
        }

        private static bool IsCrowdPrefabPath(string path)
        {
            var slash = path.LastIndexOf('/');
            var fileName = slash >= 0 ? path.Substring(slash + 1) : path;
            return fileName.StartsWith(PrefabPrefix, StringComparison.Ordinal);
        }
    }
}
