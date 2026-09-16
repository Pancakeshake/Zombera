#if UNITY_EDITOR
// PipelineSectionTemplates.cs
// Named stage ranges for the live editor, so a section you run repeatedly has a name instead of two numbers.
//
// WHY: tuning the river means running the same section over and over, and the numbers that describe it are not
// memorable. A template turns "9 to 10" into "River" and makes the intent reviewable - someone reading the
// window can see which sections the project considers meaningful.
//
// HOW IT PERSISTS: the stage IDs are stored as NAMES, not as the numbers shown in the UI. The displayed number
// is a stage's current position in the registry, so it can shift if stage order ever changes; storing the number
// would silently point an old template at a different stage after such a change. Storing the name means a
// template either resolves to the stage it was made for or reports that it no longer exists.

using System.Collections.Generic;
using System.Text;
using UnityEditor;
using Zombera.World.CityPipeline.WorldBuilder;

namespace Zombera.Editor
{
    /// <summary>Named, reusable stage ranges for the World Terrain Live Editor.</summary>
    public static class PipelineSectionTemplates
    {
        private const string Key = "Zombera.LiveEditor.SectionTemplates";

        /// <summary>A named section: a human label plus the two ends of a stage range.</summary>
        public sealed class Template
        {
            public string Name;
            public WorldBuildStageId From;
            public WorldBuildStageId To;
        }

        private static readonly List<Template> _items = new(8);
        private static bool _loaded;

        /// <summary>Saved templates, seeded with the project's usual sections on first use.</summary>
        public static IReadOnlyList<Template> All
        {
            get
            {
                EnsureLoaded();
                return _items;
            }
        }

        /// <summary>
        ///     Adds or replaces a template by name. Names are the identity, so saving the same name twice updates
        ///     the range rather than accumulating duplicates - which is what "save current as River" should do
        ///     when River already exists.
        /// </summary>
        public static void Save(string name, WorldBuildStageId from, WorldBuildStageId to)
        {
            EnsureLoaded();
            var clean = Sanitise(name);
            if (string.IsNullOrEmpty(clean))
                return;

            for (var i = 0; i < _items.Count; i++)
            {
                if (_items[i].Name != clean)
                    continue;
                _items[i].From = from;
                _items[i].To = to;
                Persist();
                return;
            }

            _items.Add(new Template { Name = clean, From = from, To = to });
            Persist();
        }

        public static bool Remove(string name)
        {
            EnsureLoaded();
            for (var i = 0; i < _items.Count; i++)
            {
                if (_items[i].Name != name)
                    continue;
                _items.RemoveAt(i);
                Persist();
                return true;
            }

            return false;
        }

        /// <summary>Puts the built-in sections back, for when the list has been emptied by accident.</summary>
        public static void RestoreDefaults()
        {
            _items.Clear();
            _loaded = true;
            AddDefault("Full rebuild", WorldBuildStageId.ResetGeneratedWorld, WorldBuildStageId.BuildWaterSurfaces);
            AddDefault("Terrain", WorldBuildStageId.GenerateBaseLandforms, WorldBuildStageId.ErodeLandforms);
            AddDefault("Hydrology", WorldBuildStageId.SolveHydrology, WorldBuildStageId.SolveHydrology);
            AddDefault("River", WorldBuildStageId.SolveHydrology, WorldBuildStageId.CarveWaterFeatures);
            AddDefault("Water", WorldBuildStageId.BuildOceanSurfaces, WorldBuildStageId.BuildWaterSurfaces);
            Persist();
        }

        /// <summary>Short description for a tooltip or a status line.</summary>
        public static string Describe(Template template) =>
            template == null
                ? "(none)"
                : template.Name + " = stages " + WorldBuildStageReplay.StageNumber(template.From) + " to " +
                  WorldBuildStageReplay.StageNumber(template.To);

        private static void AddDefault(string name, WorldBuildStageId from, WorldBuildStageId to) =>
            _items.Add(new Template { Name = name, From = from, To = to });

        private static void EnsureLoaded()
        {
            if (_loaded)
                return;
            _loaded = true;

            var stored = EditorPrefs.GetString(Key, string.Empty);
            if (string.IsNullOrEmpty(stored))
            {
                RestoreDefaults();
                return;
            }

            var lines = stored.Split('\n');
            for (var i = 0; i < lines.Length; i++)
                LoadOne(lines[i].Trim());
        }

        private static void LoadOne(string line)
        {
            if (string.IsNullOrEmpty(line))
                return;

            var parts = line.Split('|');
            if (parts.Length < 3)
                return;
            if (!System.Enum.TryParse<WorldBuildStageId>(parts[1], out var from))
                return;
            if (!System.Enum.TryParse<WorldBuildStageId>(parts[2], out var to))
                return;

            var name = Sanitise(parts[0]);
            if (string.IsNullOrEmpty(name))
                return;

            _items.Add(new Template { Name = name, From = from, To = to });
        }

        private static void Persist()
        {
            var builder = new StringBuilder();
            for (var i = 0; i < _items.Count; i++)
            {
                if (i > 0)
                    builder.Append('\n');
                builder.Append(_items[i].Name).Append('|')
                    .Append(_items[i].From).Append('|')
                    .Append(_items[i].To);
            }

            EditorPrefs.SetString(Key, builder.ToString());
        }

        /// <summary>Strips the field and line separators so a typed name cannot corrupt the stored format.</summary>
        private static string Sanitise(string name)
        {
            if (string.IsNullOrEmpty(name))
                return null;

            var trimmed = name.Trim();
            var builder = new StringBuilder(trimmed.Length);
            for (var i = 0; i < trimmed.Length; i++)
            {
                var c = trimmed[i];
                if (c != '|' && c != '\n' && c != '\r')
                    builder.Append(c);
            }

            return builder.ToString();
        }
    }
}
#endif
