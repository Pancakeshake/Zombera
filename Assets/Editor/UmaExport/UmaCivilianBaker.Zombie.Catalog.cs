#if UNITY_EDITOR
// UmaCivilianBaker.Zombie.Catalog.cs
// The twin sidecar writer and the UmaZombieBodyCatalog rebuild (design §3.2).
//
// THE CATALOG IS FILLED THROUGH SerializedObject. The runtime class UmaZombieBodyCatalog belongs to
// Zombera.AI and is consumed by ZombieBodySelector; this editor pass only reads its serialized
// `_entries` list, so the runtime type needs no editor-only members and no new public API.

using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using UnityEditor;
using UnityEngine;
using Zombera.AI;
using Zombera.UI.Menus.CharacterCreation;

namespace Zombera.Editor
{
    public static partial class UmaCivilianBaker
    {
        /// <summary>The one catalog asset the runtime selector loads, from Resources so a build finds it.</summary>
        public const string ZombieCatalogPath = "Assets/01_Game/00_Framework/AI/Resources/UmaZombieBodyCatalog.asset";

        private const string ZombieCatalogFolder = "Assets/01_Game/00_Framework/AI/Resources";
        private const string LegacyZombieCatalogPath = "Assets/01_Game/00_Framework/AI/Data/UmaZombieBodyCatalog.asset";
        private const string ZombieSidecarSuffix = ".zombie.json";

        /// <summary>
        ///     Writes <c>Zombie_&lt;race&gt;_&lt;seed&gt;.zombie.json</c> beside a twin. The look version and
        ///     hash come from the parameters the twin was actually baked with, and the profile colours are
        ///     the twin's baked output, read back from the profile sidecar the bake captured.
        /// </summary>
        private static void WriteZombieSidecar(CivilianBakeRequest request, CivilianSidecar civilian, UmaZombieTag tag)
        {
            if (civilian == null) return;

            var look = tag != null && tag.Look != null ? tag.Look : new UmaZombieLookParams();
            var baked = ReadBakedTwinProfile(request);
            var twin = ZombieSidecarReader.MakeTwin(
                civilian, tag != null ? tag.CivilianPrefabGuid : string.Empty,
                look.version, UmaZombieLook.ParamsHash(look),
                baked != null ? ToSidecarColor(baked.skinColor) : null,
                baked != null ? ToSidecarColor(baked.hairColor) : null,
                baked != null ? ToSidecarColor(baked.eyeColor) : null);

            var relative = ZombieTwinsFolder + "/" + ZombieNamePrefix + request.RaceName + "_" +
                           request.Seed.ToString(CultureInfo.InvariantCulture) + ZombieSidecarSuffix;
            var absolute = ProjectFolder(relative);
            try
            {
                Directory.CreateDirectory(Path.GetDirectoryName(absolute) ?? ProjectFolder(ZombieTwinsFolder));
                File.WriteAllText(absolute, JsonUtility.ToJson(twin, true), new UTF8Encoding(false));
                AssetDatabase.ImportAsset(relative);
            }
            catch (Exception exception)
            {
                Debug.LogWarning("[UmaCivilianBaker] could not write zombie sidecar " + relative + ": " +
                                 exception.Message);
            }
        }

        /// <summary>
        ///     The twin's own <c>.profile.json</c> is written by the bake from the CAPTURED profile, i.e. what
        ///     UMA actually produced, so it is the truthful source for the twin's output colours. Null when
        ///     the capture sidecar is absent or unreadable; the sidecar then falls back to the civilian's.
        /// </summary>
        private static CharacterAppearanceProfile ReadBakedTwinProfile(CivilianBakeRequest request)
        {
            var relative = request.TargetFolder + "/" + request.PrefabName + SidecarSuffix;
            var absolute = ProjectFolder(relative);
            if (!File.Exists(absolute)) return null;

            try
            {
                var sidecar = JsonUtility.FromJson<CivilianProfileSidecar>(File.ReadAllText(absolute));
                return sidecar != null ? sidecar.profile : null;
            }
            catch (Exception exception)
            {
                Debug.LogWarning("[UmaCivilianBaker] could not read baked twin profile " + relative + ": " +
                                 exception.Message);
                return null;
            }
        }

        private static SidecarColor ToSidecarColor(Color color)
        {
            return new SidecarColor { r = color.r, g = color.g, b = color.b, a = color.a };
        }

        /// <summary>
        ///     Rebuilds <see cref="ZombieCatalogPath" /> from the prefabs in <see cref="ZombieTwinsFolder" />.
        ///     Creates the asset and its folder when absent. Returns a one-line status for the bake report.
        /// </summary>
        public static string RebuildZombieCatalog()
        {
            EnsureFolderPath(ZombieCatalogFolder);
            MoveLegacyCatalog();
            var catalog = LoadOrCreateCatalog(out var created);
            if (catalog == null)
                return "FAILED: could not create " + ZombieCatalogPath;

            var serialized = new SerializedObject(catalog);
            var entries = serialized.FindProperty("_entries");
            if (entries == null)
                return "FAILED: serialized field '_entries' was not found on UmaZombieBodyCatalog.";

            var paths = FindTwinPrefabPaths();
            entries.ClearArray();

            var added = 0;
            var skipped = 0;
            for (var i = 0; i < paths.Count; i++)
            {
                if (TryWriteCatalogEntry(entries, added, paths[i])) added++;
                else skipped++;
            }

            serialized.ApplyModifiedPropertiesWithoutUndo();
            EditorUtility.SetDirty(catalog);
            // Scoped save: a project-wide SaveAssets() would flush other sessions' dirty assets in the shared editor.
            AssetDatabase.SaveAssetIfDirty(catalog);

            return "catalog " + (created ? "created" : "updated") +
                   " entries=" + added.ToString(CultureInfo.InvariantCulture) +
                   " skipped=" + skipped.ToString(CultureInfo.InvariantCulture) +
                   " path=" + ZombieCatalogPath;
        }

        /// <summary>
        ///     Moves a catalogue baked at the old Data path into Resources once. MoveAsset carries the GUID
        ///     and the .meta file, so every prefab reference keeps resolving.
        /// </summary>
        private static void MoveLegacyCatalog()
        {
            if (AssetDatabase.LoadAssetAtPath<UmaZombieBodyCatalog>(LegacyZombieCatalogPath) == null) return;

            var error = AssetDatabase.MoveAsset(LegacyZombieCatalogPath, ZombieCatalogPath);
            if (!string.IsNullOrEmpty(error))
            {
                Debug.LogWarning("[UmaCivilianBaker] could not move the zombie body catalogue to Resources: " +
                                 error);
                return;
            }

            Debug.Log("[UmaCivilianBaker] zombie body catalogue moved to " + ZombieCatalogPath +
                      " (GUID preserved).");
        }

        private static UmaZombieBodyCatalog LoadOrCreateCatalog(out bool created)
        {
            created = false;

            var catalog = AssetDatabase.LoadAssetAtPath<UmaZombieBodyCatalog>(ZombieCatalogPath);
            if (catalog != null) return catalog;

            catalog = ScriptableObject.CreateInstance<UmaZombieBodyCatalog>();
            AssetDatabase.CreateAsset(catalog, ZombieCatalogPath);
            created = true;
            return catalog;
        }

        private static List<string> FindTwinPrefabPaths()
        {
            var paths = new List<string>();
            if (!AssetDatabase.IsValidFolder(ZombieTwinsFolder)) return paths;

            var guids = AssetDatabase.FindAssets("t:Prefab", new[] { ZombieTwinsFolder });
            for (var i = 0; i < guids.Length; i++)
            {
                var path = AssetDatabase.GUIDToAssetPath(guids[i]);
                if (string.IsNullOrEmpty(path)) continue;
                if (!path.EndsWith(PrefabSuffix, StringComparison.OrdinalIgnoreCase)) continue;
                if (!Path.GetFileNameWithoutExtension(path).StartsWith(ZombieNamePrefix, StringComparison.Ordinal))
                    continue;

                if (!paths.Contains(path)) paths.Add(path);
            }

            paths.Sort(StringComparer.OrdinalIgnoreCase);
            return paths;
        }

        private static bool TryWriteCatalogEntry(SerializedProperty entries, int index, string prefabPath)
        {
            var zombie = AssetDatabase.LoadAssetAtPath<GameObject>(prefabPath);
            if (zombie == null) return false;

            var bodyId = Path.GetFileNameWithoutExtension(prefabPath).Substring(ZombieNamePrefix.Length);
            if (bodyId.Length == 0) return false;

            var sidecar = ReadTwinSidecar(prefabPath);
            var resolvedBodyId = sidecar != null && !string.IsNullOrEmpty(sidecar.bodyId) ? sidecar.bodyId : bodyId;
            var race = RaceFromSidecar(sidecar, resolvedBodyId);
            var civilian = AssetDatabase.LoadAssetAtPath<GameObject>(
                CrowdTargetFolder + "/" + CrowdNamePrefix + bodyId + PrefabSuffix);

            return TrySetEntry(
                entries, index, zombie, civilian, resolvedBodyId, race,
                SkinFromSidecar(sidecar), WardrobeFromSidecar(sidecar));
        }

        private static bool TrySetEntry(
            SerializedProperty entries, int index, GameObject zombie, GameObject civilian,
            string bodyId, string race, Color skin, string[] wardrobeGuids)
        {
            entries.arraySize = index + 1;
            var element = entries.GetArrayElementAtIndex(index);

            var zombieProperty = element.FindPropertyRelative("zombiePrefab");
            var civilianProperty = element.FindPropertyRelative("civilianPrefab");
            var bodyIdProperty = element.FindPropertyRelative("bodyId");
            var raceProperty = element.FindPropertyRelative("race");
            var skinProperty = element.FindPropertyRelative("skinColor");
            var wardrobeProperty = element.FindPropertyRelative("wardrobeGuids");
            var weightProperty = element.FindPropertyRelative("weight");

            if (zombieProperty == null || civilianProperty == null || bodyIdProperty == null ||
                raceProperty == null || skinProperty == null || wardrobeProperty == null || weightProperty == null)
            {
                entries.arraySize = index;
                return false;
            }

            zombieProperty.objectReferenceValue = zombie;
            civilianProperty.objectReferenceValue = civilian;
            bodyIdProperty.stringValue = bodyId;
            raceProperty.stringValue = race;
            skinProperty.colorValue = skin;
            weightProperty.floatValue = 1f;

            wardrobeProperty.arraySize = wardrobeGuids.Length;
            for (var i = 0; i < wardrobeGuids.Length; i++)
                wardrobeProperty.GetArrayElementAtIndex(i).stringValue = wardrobeGuids[i];

            return true;
        }

        private static ZombieSidecar ReadTwinSidecar(string prefabPath)
        {
            var stem = prefabPath.Substring(0, prefabPath.Length - PrefabSuffix.Length);
            var absolute = ProjectFolder(stem + ZombieSidecarSuffix);
            if (!File.Exists(absolute)) return null;

            try
            {
                return JsonUtility.FromJson<ZombieSidecar>(File.ReadAllText(absolute));
            }
            catch (Exception exception)
            {
                Debug.LogWarning("[UmaCivilianBaker] could not read twin sidecar " + absolute + ": " +
                                 exception.Message);
                return null;
            }
        }

        private static string RaceFromSidecar(ZombieSidecar sidecar, string bodyId)
        {
            if (sidecar != null && !string.IsNullOrEmpty(sidecar.race)) return sidecar.race;

            // bodyId is "<race>_<seed>"; the race itself never contains an underscore.
            var last = bodyId.LastIndexOf('_');
            return last > 0 ? bodyId.Substring(0, last) : bodyId;
        }

        private static Color SkinFromSidecar(ZombieSidecar sidecar)
        {
            var color = sidecar != null && sidecar.profile != null ? sidecar.profile.skinColor : null;
            return color == null ? Color.white : new Color(color.r, color.g, color.b, color.a);
        }

        private static string[] WardrobeFromSidecar(ZombieSidecar sidecar)
        {
            var wardrobe = sidecar != null ? sidecar.wardrobe : null;
            if (wardrobe == null || wardrobe.Length == 0) return Array.Empty<string>();

            var guids = new List<string>(wardrobe.Length);
            for (var i = 0; i < wardrobe.Length; i++)
            {
                var entry = wardrobe[i];
                if (entry == null || string.IsNullOrEmpty(entry.guid)) continue;
                guids.Add(entry.guid);
            }

            return guids.ToArray();
        }
    }
}
#endif
