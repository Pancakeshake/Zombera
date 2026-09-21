#if UNITY_EDITOR
// WorldRiverCoursePersistMenu.cs
// Saves the authored water courses into a project asset, so they survive a domain reload.
//
// WHY A MENU ITEM AND NOT SOMETHING AUTOMATIC. Persisting on read or on build would let a build overwrite the saved
// set with whatever happened to be in memory - including a half-finished edit - and the asset would quietly become a
// copy of the last thing that ran rather than a record of what the author intended. Saving is therefore an explicit
// act, and reading never writes.
//
// The world scene is regenerated and never saved (World_Gen.unity, ~1.7 GB), so a course authored only in the scene
// is destroyed by any script recompile. That is the whole reason this exists.

using System.Collections.Generic;
using System.Text;
using UnityEditor;
using UnityEngine;
using Zombera.World.Ocean;

namespace Zombera.Editor
{
    public static class WorldRiverCoursePersistMenu
    {
        private const string DefaultAssetFolder = "Assets/02_Shared/ScriptableObjects/World/Water";
        private const string DefaultAssetPath = WorldRiverCourseAsset.DefaultAssetPath;

        [MenuItem("Tools/World/Water/Save Authored Courses To Asset", priority = 100)]
        private static void SaveCoursesToAsset()
        {
            var source = FindSource(out var note);
            if (source == null)
            {
                Debug.LogWarning("[AuthoredWater] No WorldRiverCourseSource in the open scene: " + note);
                return;
            }

            var asset = source.PersistentAsset;
            if (asset == null)
            {
                asset = AssetDatabase.LoadAssetAtPath<WorldRiverCourseAsset>(DefaultAssetPath);
                if (asset == null)
                {
                    EnsureFolder(DefaultAssetFolder);
                    asset = ScriptableObject.CreateInstance<WorldRiverCourseAsset>();
                    AssetDatabase.CreateAsset(asset, DefaultAssetPath);
                    Debug.Log("[AuthoredWater] Created " + DefaultAssetPath);
                }

                source.PersistentAsset = asset;
            }

            var written = source.PersistCoursesToAsset();
            if (written == 0)
            {
                Debug.LogWarning(
                    "[AuthoredWater] Nothing to save: the source holds no courses OF ITS OWN. It may already be " +
                    "reading from the asset, in which case there is nothing new to persist.");
                return;
            }

            EditorUtility.SetDirty(asset);
            AssetDatabase.SaveAssets();

            var names = new StringBuilder();
            var courses = source.Courses;
            for (var i = 0; i < courses.Count; i++)
                names.Append(i == 0 ? string.Empty : ", ").Append(courses[i]?.Name).Append('(')
                    .Append(courses[i]?.PointCount ?? 0).Append(" pts)");

            Debug.Log(
                $"[AuthoredWater] Saved {written} course(s) to {AssetDatabase.GetAssetPath(asset)}: {names}. " +
                "They now survive a domain reload; the source reads them whenever it holds none of its own.");
        }

        [MenuItem("Tools/World/Water/Load Authored Courses From Asset", priority = 101)]
        private static void LoadCoursesFromAsset()
        {
            var source = FindSource(out var note);
            if (source == null)
            {
                Debug.LogWarning("[AuthoredWater] No WorldRiverCourseSource in the open scene: " + note);
                return;
            }

            var loaded = source.LoadCoursesFromAsset();
            if (loaded == 0)
            {
                Debug.LogWarning(
                    "[AuthoredWater] Nothing loaded. Assign a WorldRiverCourseAsset on the source, or create one at " +
                    DefaultAssetPath + " with Tools ▸ World ▸ Water ▸ Save Authored Courses To Asset.");
                return;
            }

            Debug.Log($"[AuthoredWater] Loaded {loaded} course(s) from the asset into the source's own list.");
        }

        [MenuItem("Tools/World/Water/Report Authored Course Source", priority = 102)]
        private static void ReportSource()
        {
            var source = FindSource(out var note);
            if (source == null)
            {
                Debug.Log("[AuthoredWater] No source. " + note);
                return;
            }

            var report = new StringBuilder("[AuthoredWater] source on '").Append(source.gameObject.name).Append('\'');
            report.Append("\n  own courses: ").Append(source.Courses.Count);
            report.Append("\n  asset: ").Append(source.PersistentAsset == null
                ? "none assigned"
                : AssetDatabase.GetAssetPath(source.PersistentAsset));
            report.Append("\n  reading from asset: ").Append(source.IsReadingFromAsset);
            Debug.Log(report.ToString());
        }

        /// <summary>
        ///     The scene's source, or null with a reason. Reports MULTIPLE sources rather than picking one, because
        ///     saving the wrong one would silently persist a different set of courses than the caller meant.
        /// </summary>
        private static WorldRiverCourseSource FindSource(out string note)
        {
            var found = Object.FindObjectsByType<WorldRiverCourseSource>(
                FindObjectsInactive.Include, FindObjectsSortMode.None);
            if (found == null || found.Length == 0)
            {
                note = "none exists in the open scene.";
                return null;
            }

            if (found.Length > 1)
            {
                var names = new StringBuilder();
                for (var i = 0; i < found.Length; i++)
                    names.Append(i == 0 ? string.Empty : ", ").Append(found[i].gameObject.name);
                note = found.Length + " exist (" + names + "); remove all but one so the target is unambiguous.";
                return null;
            }

            note = string.Empty;
            return found[0];
        }

        /// <summary>Creates a project folder path, one segment at a time - AssetDatabase needs each to exist.</summary>
        private static void EnsureFolder(string folder)
        {
            if (AssetDatabase.IsValidFolder(folder))
                return;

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
