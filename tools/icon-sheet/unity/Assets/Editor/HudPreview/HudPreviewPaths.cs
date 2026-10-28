namespace Zombera.Editor.HudPreview
{
    /// <summary>
    ///     Every path, size and layer the HUD preview touches, in one place.
    /// </summary>
    /// <remarks>
    ///     RELATIVE INPUTS ARE RESOLVED AGAINST THE PROJECT ROOT, NOT THE PROCESS WORKING DIRECTORY. The editor's
    ///     working directory has been the project root in every session so far, but that is an observation and not a
    ///     guarantee - and a tool that silently reads a different folder's <c>hud_layout.json</c> is exactly the kind
    ///     of failure that looks like a layout bug. <see cref="Full" /> anchors everything to
    ///     <c>Application.dataPath</c>'s parent, which is the project root by definition.
    ///     <para>
    ///         ASSET PATHS STAY FORWARD-SLASHED. They are handed to <c>AssetDatabase</c>, which rejects a backslash
    ///         path; only the filesystem-side helpers combine them with the platform separator.
    ///     </para>
    /// </remarks>
    internal static class HudPreviewPaths
    {
        /// <summary>The design space the layout spec is measured in, and the size the capture renders.</summary>
        public const int DesignWidth = 1672;

        /// <summary>See <see cref="DesignWidth" />.</summary>
        public const int DesignHeight = 940;

        /// <summary>Unity's built-in UI layer, which is the only layer the capture camera draws.</summary>
        public const int UiLayer = 5;

        public const string SpriteFolder = "Assets/02_Shared/Art/UI/HudPreview/Sprites";

        public const string PrefabFolder = "Assets/02_Shared/Prefabs/Systems/UI/HudPreview";

        public const string PrefabPath = PrefabFolder + "/HudPreviewCanvas.prefab";

        /// <summary>The layout spec, written by the parallel tooling. Read at run time, never bundled.</summary>
        public const string LayoutFile = "tools/icon-sheet/hud_layout.json";

        /// <summary>The optional dialogue layout, added as the Dialogue group and saved inactive.</summary>
        public const string DialogueLayoutFile = "tools/icon-sheet/dialogue_layout.json";

        /// <summary>The one face preview text uses; assigned through <c>m_fontAsset</c>, never a typed load.</summary>
        public const string FontAsset = "Assets/TextMesh Pro/Resources/Fonts & Materials/LiberationSans SDF.asset";

        /// <summary>The manifest that lists every source sheet and how its tiles are named.</summary>
        public const string SheetsFile = "tools/icon-sheet/sheets.json";

        /// <summary>One folder per sheet, holding the offline cut this tool validates itself against.</summary>
        public const string SheetsArtifactFolder = "artifacts/icon-sheet/sheets";

        /// <summary>Preferred source of sprites that are derived offline rather than cut from a sheet.</summary>
        public const string NamedAllFolder = "artifacts/icon-sheet/named_all";

        /// <summary>Where a derived sprite is read from when <see cref="NamedAllFolder" /> has no copy.</summary>
        public const string NamedFallbackFolder = "artifacts/icon-sheet/named";

        public static string ProjectRoot
        {
            get { return System.IO.Path.GetDirectoryName(UnityEngine.Application.dataPath); }
        }

        /// <summary>The artifact folder for one sheet, named by its manifest stem.</summary>
        public static string SheetArtifact(string stem)
        {
            return SheetsArtifactFolder + "/" + stem;
        }

        /// <summary>The cut this tool validates itself against, generated offline by the same Measure.</summary>
        public static string OfflineRectsFile(string stem)
        {
            return SheetArtifact(stem) + "/rects.json";
        }

        /// <summary>Where this tool publishes its own cut of a sheet, in the offline file's shape.</summary>
        public static string UnityRectsFile(string stem)
        {
            return SheetArtifact(stem) + "/unity-rects.json";
        }

        /// <summary>A derived sprite's path inside one of its two candidate folders.</summary>
        public static string DerivedFile(string folder, string name)
        {
            return folder + "/" + name + ".png";
        }

        /// <summary>Turns a project-relative path into an absolute filesystem path.</summary>
        public static string Full(string projectRelative)
        {
            var root = ProjectRoot;
            var local = projectRelative.Replace('/', System.IO.Path.DirectorySeparatorChar);
            return System.IO.Path.Combine(root, local);
        }
    }
}
