using UnityEditor;
using UnityEngine;

namespace Zombera.Editor.CharacterCreatorUI
{
    /// <summary>
    ///     Loads named sub-sprites off the character-creator icon atlas.
    /// </summary>
    /// <remarks>
    ///     The atlas is a single PNG sliced through its <c>TextureImporter</c>, so its tiles are SUB-assets rather
    ///     than assets in their own right. <c>LoadAssetAtPath&lt;Sprite&gt;</c> returns only the first one, which is
    ///     why an earlier version of this appeared to find nothing; <c>LoadAllAssetsAtPath</c> is the call that
    ///     reaches the rest.
    ///     <para>
    ///         A missing name is reported ONCE per name rather than on every request, because these are called
    ///         dozens of times per build and a re-exported atlas would otherwise bury the console.
    ///     </para>
    /// </remarks>
    public static class CharacterCreatorAtlas
    {
        /// <summary>The icon atlas. This is the ONLY place its path is written down.</summary>
        /// <remarks>
        ///     EVERY holder of this path reads it from here. It used to be a literal duplicated across five files, and
        ///     when the art moved from <c>Art/</c> into <c>Art/UI/</c> only some of the copies were updated. The
        ///     slicer then reported "atlas not found" and returned early for a dozen runs, leaving an OLD rects file
        ///     on disk that every downstream reader - the namer, the extractor and the diagnostics - agreed with. A
        ///     single constant cannot drift from itself.
        /// </remarks>
        public const string Path = "Assets/02_Shared/Art/UI/charactercreatoricons.png";

        /// <summary>The art reference the panel metrics were measured from.</summary>
        public const string ReferenceImagePath = "Assets/02_Shared/Art/UI/CharacterCreator.png";

        private static readonly System.Collections.Generic.Dictionary<string, Sprite> Cache =
            new System.Collections.Generic.Dictionary<string, Sprite>();

        private static readonly System.Collections.Generic.HashSet<string> Reported =
            new System.Collections.Generic.HashSet<string>();

        /// <summary>Loads a named tile, or null if the atlas does not carry that name.</summary>
        public static Sprite Sprite(string name)
        {
            if (string.IsNullOrEmpty(name)) return null;

            if (Cache.TryGetValue(name, out var cached) && cached != null) return cached;

            foreach (var asset in AssetDatabase.LoadAllAssetsAtPath(Path))
            {
                if (asset is not Sprite s || s.name != name) continue;

                Cache[name] = s;
                return s;
            }

            if (Reported.Add(name))
                Debug.LogWarning("[CharacterCreatorAtlas] no sub-sprite named '" + name + "' on " + Path
                                 + ". Run Tools > Character Creator > Slice Icon Atlas, then Name Atlas Sprites.");

            return null;
        }

        /// <summary>Drops the cache, so a re-slice is picked up without restarting the editor.</summary>
        public static void Invalidate()
        {
            Cache.Clear();
            Reported.Clear();
        }
    }
}
