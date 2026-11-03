// Provenance stamped on the root of every prefab the modular house generator writes: the seed it actually used
// (including a time seed) plus the settings that fed the plan. RegenerateInPlace reads it back so a rebuild can
// ask for the same random stream instead of a fresh time seed. The component lives only on prefabs generated
// after this class exists; no existing prefab is rewritten to add it.

using System;
using UnityEngine;

namespace Zombera.World.City.Interiors
{
    /// <summary>Serialized generator provenance on a generated building's root.</summary>
    /// <remarks>
    ///     A component rather than a sidecar so it moves with the prefab and survives hand edits of the
    ///     hierarchy: renaming, re-parenting or deleting children never drops the root component. It deliberately
    ///     does not touch <see cref="HouseIdentity" /> or the plan asset, because adding serialized fields there
    ///     would make the next plan/proxy re-bake write them into every existing house.
    /// </remarks>
    public sealed class HouseGenerationRecordMarker : MonoBehaviour
    {
        /// <summary>Bumped when the recorded meaning of a field changes; the seed stays usable across bumps.</summary>
        public const int CurrentGeneratorVersion = 1;

        [Serializable]
        public sealed class Record
        {
            public int GeneratorVersion = CurrentGeneratorVersion;

            /// <summary>The seed passed to the generator's random source — never 0 meaning "unset".</summary>
            public int Seed;

            /// <summary>True when <see cref="Seed"/> came from a fixed seed; false when it was the time seed actually rolled.</summary>
            public bool SeedWasFixed;

            public int Category;
            public int TemplateIndex;
            public string TemplateName = string.Empty;
            public int FootprintWidth;
            public int FootprintDepth;
            public int FloorCount;

            public bool UseManualGeneration;
            public int GroundDoorCount;
            public int RoomCount;
            public int MinRoomsPerFloor;
            public int MaxRoomsPerFloor;
            public int MinCells;
            public int MaxCells;
            public int FixedWidthCells;
            public int FixedDepthCells;
            public float WindowChance;
            public bool SkyscraperMode;
            public int SkyscraperShrinkStartFloor;
            public int SkyscraperShrinkStep;
            public bool SkipRoofAndCeiling;
            public bool CreateRoomFloorVisuals;
            public bool HideInteriorRoofAndCeilingGroups;
            public bool HideInteriorProps;
            public Vector3 DoorScale;

            // External data that feeds the plan. Paths, not references, so a moved asset is visible as drift
            // instead of silently re-pointing the record.
            public string KitConfigPath = string.Empty;
            public string RoomSettingsPath = string.Empty;
            public string ArchetypeLibraryPath = string.Empty;
            public string SkinTablePath = string.Empty;
            public string StairPrefabFileName = string.Empty;
            public string UpperFloorPrefabFileName = string.Empty;
            public string RoofPrefabPath = string.Empty;
            public string ExteriorStairsPrefabPath = string.Empty;
            public string ExteriorDoorSourcePath = string.Empty;
            public string InteriorDoorSourcePath = string.Empty;

            /// <summary>Field-for-field copy, so a stored record cannot alias the caller's instance.</summary>
            public Record Clone()
            {
                var copy = new Record();
                copy.CopyFrom(this);
                return copy;
            }

            public void CopyFrom(Record source)
            {
                if (source == null)
                    return;

                GeneratorVersion = source.GeneratorVersion;
                Seed = source.Seed;
                SeedWasFixed = source.SeedWasFixed;
                Category = source.Category;
                TemplateIndex = source.TemplateIndex;
                TemplateName = source.TemplateName ?? string.Empty;
                FootprintWidth = source.FootprintWidth;
                FootprintDepth = source.FootprintDepth;
                FloorCount = source.FloorCount;
                UseManualGeneration = source.UseManualGeneration;
                GroundDoorCount = source.GroundDoorCount;
                RoomCount = source.RoomCount;
                MinRoomsPerFloor = source.MinRoomsPerFloor;
                MaxRoomsPerFloor = source.MaxRoomsPerFloor;
                MinCells = source.MinCells;
                MaxCells = source.MaxCells;
                FixedWidthCells = source.FixedWidthCells;
                FixedDepthCells = source.FixedDepthCells;
                WindowChance = source.WindowChance;
                SkyscraperMode = source.SkyscraperMode;
                SkyscraperShrinkStartFloor = source.SkyscraperShrinkStartFloor;
                SkyscraperShrinkStep = source.SkyscraperShrinkStep;
                SkipRoofAndCeiling = source.SkipRoofAndCeiling;
                CreateRoomFloorVisuals = source.CreateRoomFloorVisuals;
                HideInteriorRoofAndCeilingGroups = source.HideInteriorRoofAndCeilingGroups;
                HideInteriorProps = source.HideInteriorProps;
                DoorScale = source.DoorScale;
                KitConfigPath = source.KitConfigPath ?? string.Empty;
                RoomSettingsPath = source.RoomSettingsPath ?? string.Empty;
                ArchetypeLibraryPath = source.ArchetypeLibraryPath ?? string.Empty;
                SkinTablePath = source.SkinTablePath ?? string.Empty;
                StairPrefabFileName = source.StairPrefabFileName ?? string.Empty;
                UpperFloorPrefabFileName = source.UpperFloorPrefabFileName ?? string.Empty;
                RoofPrefabPath = source.RoofPrefabPath ?? string.Empty;
                ExteriorStairsPrefabPath = source.ExteriorStairsPrefabPath ?? string.Empty;
                ExteriorDoorSourcePath = source.ExteriorDoorSourcePath ?? string.Empty;
                InteriorDoorSourcePath = source.InteriorDoorSourcePath ?? string.Empty;
            }
        }

        [SerializeField] private Record _record;

        /// <summary>The recorded provenance, or null on a prefab generated before the record existed.</summary>
        public Record Data => _record;

        /// <summary>Stores a copy; passing null clears the record (only used by tests).</summary>
        public void Store(Record record)
        {
            _record = record != null ? record.Clone() : null;
        }
    }
}
