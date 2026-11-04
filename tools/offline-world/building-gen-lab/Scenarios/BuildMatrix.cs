using System;
using System.Collections.Generic;
using UnityEngine;
using Zombera.Editor;
using Zombera.World.City;

namespace Zombera.BuildingGenLab
{
    /// <summary>One bounded sweep entry: category, template, footprint and floor count.</summary>
    public sealed class BuildConfig
    {
        public CityDistrictType Category;
        public int TemplateIndex;
        public string TemplateName;
        public int Width;
        public int Depth;
        public int Floors;
        public bool Skyscraper;
        public bool Legacy;

        /// <summary>True for a configuration production does not build: a forced floor count or Legacy.</summary>
        public bool Stress;
        public int MinRooms;
        public int MaxRooms;

        public GeneratorSettings CreateSettings(BuildingArchetypeLibrary library, RoomSettings roomSettings, int seed)
        {
            var settings = new GeneratorSettings
            {
                BuildingCategoryOverride = Category,
                SelectedTemplateIndex = TemplateIndex,
                UseManualGeneration = true,
                FloorCount = Floors,
                FixedWidthCells = Width,
                FixedDepthCells = Depth,
                SkyscraperMode = Skyscraper,
                UseFixedRandomSeed = true,
                RandomSeed = seed,
                RoomSettings = roomSettings,
                ArchetypeLibrary = Legacy ? null : library,
                GroundDoorCount = 1
            };

            if (Legacy)
            {
                settings.MinRoomsPerFloor = MinRooms;
                settings.MaxRoomsPerFloor = MaxRooms;
            }

            return settings;
        }
    }

    /// <summary>Builds the stable sweep from the shipped archetype library.</summary>
    public static class BuildMatrix
    {
        private static readonly (int Width, int Depth)[] LegacySizes =
        {
            (3, 3), (4, 4), (6, 5)
        };

        public static List<BuildConfig> Build(BuildingArchetypeLibrary library)
        {
            var configs = new List<BuildConfig>();
            foreach (CityDistrictType category in Enum.GetValues(typeof(CityDistrictType)))
                AddCategory(configs, library, category);

            configs.Sort(Compare);
            return configs;
        }

        private static void AddCategory(List<BuildConfig> configs, BuildingArchetypeLibrary library,
            CityDistrictType category)
        {
            var templates = library != null ? library.GetTemplatesForLotType(category) : null;
            if (templates == null || templates.Length == 0)
                return;

            for (var index = 0; index < templates.Length; index++)
                AddTemplate(configs, category, templates[index], index);

            if (category == CityDistrictType.Residential)
                AddLegacyGroup(configs);
        }

        private static void AddTemplate(List<BuildConfig> configs, CityDistrictType category,
            ResidentialHouseTemplate template, int index)
        {
            if (template == null)
                return;

            var name = string.IsNullOrWhiteSpace(template.DisplayName) ? template.name : template.DisplayName;
            var widths = AxisValues(TemplateMinWidth(template), TemplateMaxWidth(template));
            var depths = AxisValues(TemplateMinDepth(template), TemplateMaxDepth(template));
            var preferred = PreferredFloorCount(template);
            var floors = FloorValues(category, name, preferred);

            foreach (var width in widths)
            foreach (var depth in depths)
            foreach (var floor in floors)
            {
                configs.Add(new BuildConfig
                {
                    Category = category,
                    TemplateIndex = index,
                    TemplateName = name,
                    Width = width,
                    Depth = depth,
                    Floors = floor,
                    Skyscraper = ShouldUseSkyscraperMode(category, floor, name),
                    Stress = floor != preferred
                });
            }
        }

        private static void AddLegacyGroup(List<BuildConfig> configs)
        {
            foreach (var (width, depth) in LegacySizes)
            for (var floor = 1; floor <= 2; floor++)
            {
                configs.Add(new BuildConfig
                {
                    Category = CityDistrictType.Residential,
                    TemplateIndex = -1,
                    TemplateName = null,
                    Width = width,
                    Depth = depth,
                    Floors = floor,
                    Skyscraper = false,
                    Legacy = true,
                    Stress = true,
                    MinRooms = 3,
                    MaxRooms = 5
                });
            }
        }

        private static List<int> AxisValues(int minValue, int maxValue)
        {
            var min = Mathf.Max(ModularSingleLevelHouseGeneratorTool.MinFootprintCells,
                Mathf.Min(ModularSingleLevelHouseGeneratorTool.MaxFootprintCells, minValue));
            var max = Mathf.Max(ModularSingleLevelHouseGeneratorTool.MinFootprintCells,
                Mathf.Min(ModularSingleLevelHouseGeneratorTool.MaxFootprintCells, maxValue));
            if (max < min)
                max = min;

            var count = max - min + 1;
            var values = new List<int>(5);
            if (count <= 5)
            {
                for (var value = min; value <= max; value++)
                    values.Add(value);
                return values;
            }

            for (var i = 0; i < 5; i++)
            {
                var offset = (int)Math.Round((count - 1) * i / 4.0, MidpointRounding.AwayFromZero);
                var value = min + offset;
                if (!values.Contains(value))
                    values.Add(value);
            }

            return values;
        }

        private static List<int> FloorValues(CityDistrictType category, string name, int preferred)
        {
            var values = new List<int> { preferred };
            if (preferred == 1 && !ShouldUseSkyscraperMode(category, preferred, name))
                values.Add(2);
            return values;
        }

        private static int PreferredFloorCount(ResidentialHouseTemplate template) =>
            template.PreferredFloorCount > 0 ? template.PreferredFloorCount : 1;

        private static int TemplateMinWidth(ResidentialHouseTemplate template) =>
            Mathf.Max(ModularSingleLevelHouseGeneratorTool.MinFootprintCells, template.MinFootprintWidth);

        private static int TemplateMaxWidth(ResidentialHouseTemplate template) =>
            ClampAxis(template.MaxFootprintWidth, TemplateMinWidth(template));

        private static int TemplateMinDepth(ResidentialHouseTemplate template)
        {
            var depth = template.MinFootprintDepth > 0 ? template.MinFootprintDepth : template.MinFootprintWidth;
            return Mathf.Max(ModularSingleLevelHouseGeneratorTool.MinFootprintCells, depth);
        }

        private static int TemplateMaxDepth(ResidentialHouseTemplate template)
        {
            var depth = template.MaxFootprintDepth > 0 ? template.MaxFootprintDepth : template.MaxFootprintWidth;
            return ClampAxis(depth, TemplateMinDepth(template));
        }

        private static int ClampAxis(int maxValue, int minValue)
        {
            var clamped = maxValue > 0
                ? Mathf.Min(ModularSingleLevelHouseGeneratorTool.MaxFootprintCells, maxValue)
                : ModularSingleLevelHouseGeneratorTool.MaxFootprintCells;
            return clamped < minValue ? minValue : clamped;
        }

        private static bool ShouldUseSkyscraperMode(CityDistrictType category, int floors, string name)
        {
            if (category == CityDistrictType.CityCore && floors >= 12)
                return true;
            return name != null && name.IndexOf("skyscraper", StringComparison.OrdinalIgnoreCase) >= 0;
        }

        private static int Compare(BuildConfig a, BuildConfig b)
        {
            var byCategory = ((int)a.Category).CompareTo((int)b.Category);
            if (byCategory != 0) return byCategory;
            var byTemplate = a.TemplateIndex.CompareTo(b.TemplateIndex);
            if (byTemplate != 0) return byTemplate;
            var byWidth = a.Width.CompareTo(b.Width);
            if (byWidth != 0) return byWidth;
            var byDepth = a.Depth.CompareTo(b.Depth);
            if (byDepth != 0) return byDepth;
            return a.Floors.CompareTo(b.Floors);
        }
    }
}
