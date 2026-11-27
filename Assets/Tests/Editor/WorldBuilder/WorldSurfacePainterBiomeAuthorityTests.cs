#if UNITY_EDITOR
// WorldSurfacePainterBiomeAuthorityTests.cs
// Proves the allocated BiomeField is the single paint authority: the winning record's authored
// surface stack lands on the alphamap with no macro-zone bypass, including Scrubland's dry-rock
// layers — which is where the retired desert / badlands / ashland ground now lives.

using System;
using System.Collections.Generic;
using System.Reflection;
using NUnit.Framework;
using UnityEngine;
using Zombera.Core;
using Zombera.World.CityPipeline.WorldBuilder;

namespace Zombera.Tests.Editor.WorldBuilder
{
    public sealed class BiomePaintTransitionTests
    {
        [Test]
        public void BorderPaint_IsContinuous_AndKeepsDominantClassification()
        {
            var field = new BiomeField(5, 1,
                new[] { "Plains", "Forest" });
            var blend = new[] { 1f, 0.7f, 0.3f, 0f, 0f };
            for (var cell = 0; cell < field.Width; cell++)
            {
                var own = cell < 2 ? 0 : 1;
                field.DominantBiomeIndex[cell] = own;
                field.Weights[field.WeightIndex(cell, 0)] = blend[cell];
                field.Weights[field.WeightIndex(cell, 1)] = 1f - blend[cell];
                field.BiomeBorderNeighbor[cell] = 1 - own;
                field.BiomeBorderDistance[cell] = (byte)(cell < 2 ? 1 - cell : cell - 2);
            }

            float Sample(float x, int index) => BiomePaintTransition.Sample(
                field, Vector2.zero, 10f, new Vector2(x, 5f), index, 2);

            Assert.That(Sample(20f, 0), Is.EqualTo(0.5f).Within(0.0001f));
            Assert.That(Sample(19.99f, 0) - Sample(20.01f, 0), Is.InRange(0f, 0.001f));
            Assert.That(Sample(25f, 0) + Sample(25f, 1), Is.EqualTo(1f).Within(0.0001f));
            Assert.That(Sample(45f, 0), Is.Zero);
            Assert.That(field.DominantBiomeIndex, Is.EqualTo(new[] { 0, 0, 1, 1, 1 }));
        }
    }

    public sealed class WorldSurfacePainterBiomeAuthorityTests
    {
        private const int Layers = 32;
        private const int GrassGreen = 0;
        private const int GrassYellow = 1;
        private const int SparseGrass = 4;
        private const int CliffRed = 8;
        private const int DesertSand = 17;
        private const int LavaRock = 18;
        private const int LavaGround = 19;
        private const int BlackDirt = 20;
        private const int MeadowGrass = 27;

        private const int Side = 4;

        private GameObject _gameObject;
        private WorldSurfacePainter _painter;
        private WorldBiomePalette _biomePalette;
        private List<WorldBiomeRecord> _naturalRecords;
        private List<string> _stableIds;
        private LandformField _landforms;
        private HydrologyPlan _water;
        private BiomeField _biomes;

        [SetUp]
        public void SetUp()
        {
            _gameObject = new GameObject("BiomeAuthorityPainter");
            _painter = _gameObject.AddComponent<WorldSurfacePainter>();

            _biomePalette = ScriptableObject.CreateInstance<WorldBiomePalette>();
            _biomePalette.ApplyProgrammaticDefaults();

            _naturalRecords = new List<WorldBiomeRecord>();
            _stableIds = new List<string>();
            foreach (var record in _biomePalette.Biomes)
            {
                if (record == null || record.IsCityAreaOverlay)
                    continue;
                _naturalRecords.Add(record);
                _stableIds.Add(record.StableId);
            }

            var landformProfile = ScriptableObject.CreateInstance<LandformProfile>();
            var session = WorldMapSession.Create(
                WorldMapSizeTier.Medium,
                seed: 42,
                profileVersion: 1,
                originXZ: Vector2.zero,
                tilesPerSide: 4,
                tileSizeMeters: 500f);

            _painter.BindBiomePalette(_biomePalette);
            _painter.PreparePalette(ScriptableObject.CreateInstance<WorldSurfacePalette>());
            _painter.BindPaintContext(
                session, landformProfile, ScriptableObject.CreateInstance<TerrainPaintProfile>());

            var cellSize = session.WorldBoundsXZ.width / Side;
            _landforms = new LandformField(Side, Side, cellSize, session.WorldBoundsXZ.min);
            for (var i = 0; i < _landforms.WorldHeights.Length; i++)
                _landforms.WorldHeights[i] = 180f;

            _water = new HydrologyPlan(Side, Side, cellSize, session.WorldBoundsXZ.min);
            for (var i = 0; i < _water.WaterClass.Length; i++)
            {
                _water.WaterClass[i] = WorldWaterClass.None;
                _water.DistanceToWaterMeters[i] = 500f;
                _water.FlowAccumulation[i] = 1f;
            }

            _biomes = BuildOneHotField();
            _painter.PreparePaintSession(_landforms, _water, _biomes);
        }

        [TearDown]
        public void TearDown() => UnityEngine.Object.DestroyImmediate(_gameObject);

        [Test]
        public void AllocatedScrublandCell_PaintsItsDryGroundStack()
        {
            var map = PaintCell(WorldBiomeIds.Scrubland);

            Assert.That(
                map[0, 0, SparseGrass], Is.EqualTo(0.28f).Within(0.001f),
                "Dry open ground owns the Scrubland base.");
            Assert.That(
                map[0, 0, MeadowGrass], Is.EqualTo(0.20f).Within(0.001f),
                "Meadow grass is the Scrubland secondary.");
            Assert.That(
                map[0, 0, BlackDirt], Is.EqualTo(0.18f).Within(0.001f),
                "Black ground must come from the palette record.");
            Assert.That(
                map[0, 0, CliffRed], Is.EqualTo(0.10f).Within(0.001f),
                "The dry rock face must come from the palette record.");
            Assert.That(
                map[0, 0, SparseGrass],
                Is.GreaterThan(map[0, 0, CliffRed]),
                "Dry open ground must dominate over the rock face, not the other way round.");
        }

        [Test]
        public void AllocatedScrublandCell_KeepsItsAuthoredSandOnTheCoast()
        {
            // DesertSand and SandCracks are the sandy ground the retired desert / dune biomes owned.
            var map = PaintCell(WorldBiomeIds.Scrubland);

            Assert.That(
                map[0, 0, DesertSand], Is.EqualTo(0.12f).Within(0.001f),
                "Scrubland must still author its own dry sand.");
        }

        [Test]
        public void AllocatedPlainsCell_PaintsOnlyItsOwnStack()
        {
            var map = PaintCell(WorldBiomeIds.Plains);

            Assert.That(map[0, 0, GrassGreen], Is.EqualTo(0.50f).Within(0.001f));
            Assert.That(map[0, 0, GrassYellow], Is.EqualTo(0.35f).Within(0.001f));
            Assert.That(map[0, 0, SparseGrass], Is.EqualTo(0f).Within(0.0001f), "Plains must not borrow Scrubland ground.");
            Assert.That(map[0, 0, LavaRock], Is.EqualTo(0f).Within(0.0001f), "Lava must never leak onto a Plains cell.");
            Assert.That(map[0, 0, LavaGround], Is.EqualTo(0f).Within(0.0001f));
        }

        // ---------------------------------------------------------------- helpers

        /// <summary>One-hot allocated field: cell 0 is the requested biome, everything else Plains.</summary>
        private BiomeField BuildOneHotField()
        {
            var field = new BiomeField(Side, Side, _stableIds.ToArray());
            var plains = _stableIds.IndexOf(WorldBiomeIds.Plains);
            for (var cell = 0; cell < field.DominantBiomeIndex.Length; cell++)
            {
                field.DominantBiomeIndex[cell] = plains;
                field.Weights[field.WeightIndex(cell, plains)] = 1f;
            }

            return field;
        }

        private float[,,] PaintCell(string stableId)
        {
            var index = _stableIds.IndexOf(stableId);
            Assert.GreaterOrEqual(index, 0, $"'{stableId}' missing from the palette.");
            _biomes.DominantBiomeIndex[0] = index;
            for (var b = 0; b < _biomes.BiomeCount; b++)
                _biomes.Weights[_biomes.WeightIndex(0, b)] = b == index ? 1f : 0f;

            var map = new float[1, 1, Layers];
            InvokeApplyBlendedBiomeSurfaces(map);
            return map;
        }

        private void InvokeApplyBlendedBiomeSurfaces(float[,,] map)
        {
            var argsType = typeof(WorldSurfacePainter).GetNestedType(
                "BiomeBlendPaintArgs", BindingFlags.NonPublic);
            Assert.IsNotNull(argsType, "BiomeBlendPaintArgs not found.");

            var targetType = typeof(WorldSurfacePainter).GetNestedType(
                "AlphamapWriteTarget", BindingFlags.NonPublic);
            Assert.IsNotNull(targetType, "AlphamapWriteTarget not found.");

            var coordsType = typeof(WorldSurfacePainter).GetNestedType(
                "BiomeBilinearCoords", BindingFlags.NonPublic);
            Assert.IsNotNull(coordsType, "BiomeBilinearCoords not found.");

            var target = Activator.CreateInstance(targetType, new object[] { map, 0, 0, Layers });
            var args = Activator.CreateInstance(argsType);
            Set(argsType, args, "Target", target);
            Set(argsType, args, "Biomes", _biomes);
            Set(argsType, args, "NaturalRecords", _naturalRecords);
            Set(argsType, args, "Landforms", _landforms);
            Set(argsType, args, "Cell", 0);
            Set(argsType, args, "Coords", Activator.CreateInstance(coordsType));
            Set(argsType, args, "ElevAbove", 200f);
            Set(argsType, args, "Slope", 18f);
            Set(argsType, args, "InteriorMask", 0f);
            Set(argsType, args, "WorldX", _landforms.CellCenterXZ(0, 0).x);
            Set(argsType, args, "WorldZ", _landforms.CellCenterXZ(0, 0).y);

            var method = typeof(WorldSurfacePainter).GetMethod(
                "ApplyBlendedBiomeSurfaces", BindingFlags.Instance | BindingFlags.NonPublic);
            Assert.IsNotNull(method, "ApplyBlendedBiomeSurfaces not found.");
            method.Invoke(_painter, new[] { args });
        }

        private static void Set(Type type, object instance, string fieldName, object value)
        {
            var field = type.GetField(fieldName, BindingFlags.Instance | BindingFlags.Public);
            Assert.IsNotNull(field, $"Field '{fieldName}' not found on {type.Name}.");
            field.SetValue(instance, value);
        }
    }
}
#endif
