// Resolves palette prefabs by GUID and authored folder.
#if UNITY_EDITOR
using System.Collections.Generic;
using UnityEditor;
using UnityEngine;
using Zombera.BuildingSystem;
using Zombera.Data;

namespace Zombera.Editor
{
    public static partial class RoomPropPlacementTool
    {
        /// <summary>
        ///     Resolves a prop prefab by GUID first, then by name against the palette's folders.
        /// </summary>
        /// <param name="folderHint">
        ///     The folder the caller knows this prop came from — an entry's own source folder, or the
        ///     room's. Tried FIRST, so a prop that exists in two sets resolves to the one the palette
        ///     actually listed rather than whichever the scan happens to reach.
        /// </param>
        /// <remarks>
        ///     GUID first because a prop may be moved between folders without changing identity, and a
        ///     name lookup would then either fail or — worse — find a different prop of the same name.
        /// </remarks>
        public static GameObject ResolveProp(
            RoomPropPalette palette, string prefabName, string guid, string folderHint = null)
        {
            if (!string.IsNullOrEmpty(guid))
            {
                var byGuid = AssetDatabase.LoadAssetAtPath<GameObject>(AssetDatabase.GUIDToAssetPath(guid));
                if (byGuid != null)
                    return byGuid;
            }

            if (string.IsNullOrEmpty(prefabName))
                return null;

            if (!string.IsNullOrEmpty(folderHint))
            {
                var hinted = FindByNameIn(folderHint, prefabName);
                if (hinted != null)
                    return hinted;
            }

            // Then every folder the palette draws from: the extras' own folders, and the room's set.
            var folders = palette?.BuildSearchFolders();
            if (folders != null)
                for (var i = 0; i < folders.Count; i++)
                {
                    var found = FindByNameIn(folders[i], prefabName);
                    if (found != null)
                        return found;
                }

            return null;
        }

        /// <summary>
        ///     Maps each prop name the palette lists to the folder that palette draws it from.
        /// </summary>
        /// <remarks>
        ///     A prop name can exist in more than one set — a generic chair under a shared folder and a
        ///     chair of the same name under a room's — so resolving purely by name is ambiguous. The palette
        ///     already knows which folder each of ITS entries came from; this is that answer, keyed by name
        ///     for the instantiation loop.
        /// </remarks>
        private static Dictionary<string, string> BuildSourceFolderLookup(RoomPropPalette palette)
        {
            var lookup = new Dictionary<string, string>(System.StringComparer.Ordinal);
            if (palette == null)
                return lookup;

            var sourced = palette.BuildSourcedModules();
            for (var i = 0; i < sourced.Count; i++)
            {
                var (module, folder) = sourced[i];
                if (string.IsNullOrEmpty(module.Prefab) || string.IsNullOrEmpty(folder))
                    continue;

                lookup[module.Prefab] = folder;
            }

            return lookup;
        }

        /// <summary>Finds a prefab by exact file name under one folder, recursively.</summary>
        private static GameObject FindByNameIn(string folder, string prefabName)        {
            if (string.IsNullOrEmpty(folder) || !AssetDatabase.IsValidFolder(folder))
                return null;

            // The trailing space separates the name from the type filter; without it a name containing a
            // space searches as several loose terms and can match the wrong asset.
            var guids = AssetDatabase.FindAssets($"{prefabName} t:Prefab", new[] { folder });
            for (var i = 0; i < guids.Length; i++)
            {
                var path = AssetDatabase.GUIDToAssetPath(guids[i]);
                if (!string.Equals(System.IO.Path.GetFileNameWithoutExtension(path), prefabName,
                        System.StringComparison.Ordinal))
                    continue;

                var asset = AssetDatabase.LoadAssetAtPath<GameObject>(path);
                if (asset != null)
                    return asset;
            }

            return null;
        }


    }
}
#endif
