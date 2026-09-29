#region

using System;
using System.Collections.Generic;
using System.IO;
using UnityEngine;

#endregion

namespace Zombera.Core
{
    /// <summary>
    ///     Saves and loads named appearance profiles as JSON files under the player's persistent data folder.
    /// </summary>
    /// <remarks>
    ///     FILES ON DISK RATHER THAN <c>PlayerPrefs</c>. A profile is a document the player names and expects to keep -
    ///     it should survive a preferences reset, be readable with a text editor when something goes wrong, and be
    ///     copyable between machines. <c>PlayerPrefs</c> offers none of that on Windows, where it is a single registry
    ///     blob.
    ///     <para>
    ///         THE NAME IS SANITISED RATHER THAN TRUSTED. It reaches the file system, so an invalid character has to
    ///         become something legal instead of throwing part-way through a save that has already reported success.
    ///     </para>
    /// </remarks>
    public static class CharacterAppearanceProfileStore
    {
        private const string FolderName = "CharacterProfiles";

        private const string Extension = ".json";

        /// <summary>Longest name a file will carry, so a pasted paragraph cannot become a path.</summary>
        private const int MaxNameLength = 48;

        /// <summary>One saved profile: what it is called and the JSON that describes it.</summary>
        public readonly struct Entry
        {
            public Entry(string name, string json)
            {
                Name = name;
                Json = json;
            }

            public string Name { get; }

            public string Json { get; }
        }

        public static string Folder
        {
            get { return Path.Combine(Application.persistentDataPath, FolderName); }
        }

        /// <summary>Writes a profile under the given name, replacing any file already using it.</summary>
        public static bool Save(string name, string json)
        {
            var safe = SafeName(name);
            if (string.IsNullOrEmpty(safe) || string.IsNullOrWhiteSpace(json)) return false;

            try
            {
                Directory.CreateDirectory(Folder);
                File.WriteAllText(Path.Combine(Folder, safe + Extension), json);
                return true;
            }
            catch (Exception e)
            {
                Debug.LogWarning("[CharacterAppearanceProfileStore] Could not save '" + name + "': " + e.Message);
                return false;
            }
        }

        /// <summary>Every saved profile, ordered by name so the list does not reshuffle between reads.</summary>
        public static List<Entry> LoadAll()
        {
            var found = new List<Entry>();

            try
            {
                if (!Directory.Exists(Folder)) return found;

                var files = Directory.GetFiles(Folder, "*" + Extension);
                Array.Sort(files, StringComparer.OrdinalIgnoreCase);

                for (var i = 0; i < files.Length; i++)
                {
                    var json = File.ReadAllText(files[i]);
                    if (string.IsNullOrWhiteSpace(json)) continue;

                    found.Add(new Entry(Path.GetFileNameWithoutExtension(files[i]), json));
                }
            }
            catch (Exception e)
            {
                Debug.LogWarning("[CharacterAppearanceProfileStore] Could not list saved profiles: " + e.Message);
            }

            return found;
        }

        /// <summary>Removes a saved profile. Reports whether a file was actually deleted.</summary>
        public static bool Delete(string name)
        {
            var safe = SafeName(name);
            if (string.IsNullOrEmpty(safe)) return false;

            try
            {
                var path = Path.Combine(Folder, safe + Extension);
                if (!File.Exists(path)) return false;

                File.Delete(path);
                return true;
            }
            catch (Exception e)
            {
                Debug.LogWarning("[CharacterAppearanceProfileStore] Could not delete '" + name + "': " + e.Message);
                return false;
            }
        }

        /// <summary>Replaces anything a file name cannot carry, and bounds the length.</summary>
        private static string SafeName(string name)
        {
            if (string.IsNullOrWhiteSpace(name)) return null;

            var invalid = Path.GetInvalidFileNameChars();
            var chars = name.Trim().ToCharArray();
            for (var i = 0; i < chars.Length; i++)
            {
                if (Array.IndexOf(invalid, chars[i]) >= 0) chars[i] = '_';
            }

            var safe = new string(chars).Trim();
            return safe.Length > MaxNameLength ? safe.Substring(0, MaxNameLength).Trim() : safe;
        }
    }
}
