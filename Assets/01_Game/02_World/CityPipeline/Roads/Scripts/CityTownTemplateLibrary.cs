using System;
using System.Collections.Generic;
using System.IO;
using UnityEngine;

namespace Zombera.World.Roads
{
    /// <summary>
    ///     Loads the tested suburb pieces once. A template that fails the placement checks is skipped
    ///     and logged once; the town simply gets fewer pieces, never a broken one.
    /// </summary>
    public static class CityTownTemplateLibrary
    {
        public const string RelativeFolder =
            "Assets/01_Game/02_World/CityPipeline/Roads/Scripts/TownTemplates";
        /// <summary>Review/test hook: point the loader at another folder (null restores the search).</summary>
        public static string OverrideFolder;
        private static readonly List<TownTemplate> _templates = new();
        private static readonly HashSet<string> _logged = new(StringComparer.Ordinal);
        /// <summary>File/validation errors of the last load, so a test and the report can name them.</summary>
        public static readonly List<string> LoadReport = new();
        private static string _loadedFolder;
        private static bool _loaded;

        public static IReadOnlyList<TownTemplate> Load()
        {
            var folder = ResolveFolder();
            if (_loaded && string.Equals(folder, _loadedFolder, StringComparison.OrdinalIgnoreCase))
                return _templates;
            _loadedFolder = folder;
            _loaded = true;
            _templates.Clear();
            _logged.Clear();
            LoadReport.Clear();
            if (string.IsNullOrEmpty(folder) || !Directory.Exists(folder))
            {
                LoadReport.Add("folder missing: " + folder);
                return _templates;
            }
            var files = Directory.GetFiles(folder, "*.json");
            Array.Sort(files, StringComparer.OrdinalIgnoreCase);
            for (var i = 0; i < files.Length; i++)
            {
                TownTemplate template;
                try
                {
                    template = TownTemplateParser.Parse(File.ReadAllText(files[i]));
                }
                catch (Exception error)
                {
                    LoadReport.Add(Path.GetFileName(files[i]) + ": " + error.Message);
                    Log(files[i] + ": " + error.Message);
                    continue;
                }

                if (!TownTemplateValidator.Validate(template, out var reason))
                {
                    LoadReport.Add(template.Id + ": " + reason);
                    Log(template.Id + " rejected: " + reason);
                    continue;
                }

                _templates.Add(template);
            }

            return _templates;
        }

        private static void Log(string message)
        {
            if (!_logged.Add(message))
                return;
            try
            {
                Debug.LogWarning("[TownTemplates] " + message);
            }
            catch (Exception)
            {
                // A scene-free test host has no native log sink; the skip still happened.
            }
        }

        private static string ResolveFolder()
        {
            if (!string.IsNullOrEmpty(OverrideFolder))
                return OverrideFolder;
            var fromEnvironment = System.Environment.GetEnvironmentVariable("ZOMBERA_TOWN_TEMPLATES");
            if (!string.IsNullOrEmpty(fromEnvironment))
                return fromEnvironment;
            try
            {
                var editor = Path.Combine(UnityEngine.Application.dataPath, RelativeFolder.Substring(7));
                if (Directory.Exists(editor))
                    return editor;
            }
            catch (Exception)
            {
                // Scene-free hosts have no dataPath.
            }

            var direct = Path.Combine(Directory.GetCurrentDirectory(), RelativeFolder);
            if (Directory.Exists(direct))
                return direct;
            // The map host runs from the world-map tool folder; the C# tests from their build folder.
            var fromWorking = SearchUp(Directory.GetCurrentDirectory());
            if (fromWorking != null)
                return fromWorking;
            var fromBinary = SearchUp(AppDomain.CurrentDomain.BaseDirectory);
            if (fromBinary != null)
                return fromBinary;
            // Compile-time source folder: makes the map review independent of its working directory.
            return SourceFolder();
        }

        private static string SourceFolder(
            [System.Runtime.CompilerServices.CallerFilePath] string source = "")
        {
            var folder = Path.GetDirectoryName(source);
            return folder == null ? null : Path.Combine(folder, "TownTemplates");
        }

        private static string SearchUp(string start)
        {
            var probe = new DirectoryInfo(start);
            for (var i = 0; i < 10 && probe != null; i++, probe = probe.Parent)
            {
                var candidate = Path.Combine(probe.FullName, RelativeFolder);
                if (Directory.Exists(candidate))
                    return candidate;
            }

            return null;
        }
    }
}
