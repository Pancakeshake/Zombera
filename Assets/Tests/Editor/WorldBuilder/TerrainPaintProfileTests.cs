#if UNITY_EDITOR
using NUnit.Framework;
using UnityEditor;
using UnityEngine;
using Zombera.World.CityPipeline.WorldBuilder;

namespace Zombera.Tests.Editor.WorldBuilder
{
    /// <summary>
    ///     Terrain paint ownership: <see cref="TerrainPaintProfile"/> is the sole owner of paint policy,
    ///     and its values plus the surface palette mapping must reach the world fingerprint.
    ///
    ///     WHY IT EXISTS. The policy used to be split four ways — the palette and algorithm version on
    ///     <see cref="WorldGenerationProfile"/>, the border feather / dominant threshold / mountain paint
    ///     mask on <see cref="LandformProfile"/>, and the biome coast band read from
    ///     <c>HydrologyProfile.ShoreBlendWidthMeters</c>, a carving number. A value could therefore change
    ///     without changing the fingerprint, so a cached world silently survived a paint change. These
    ///     tests fail if any of those values stops being hashed.
    /// </summary>
    public sealed class TerrainPaintProfileTests
    {
        private TerrainPaintProfile _paint;
        private WorldSurfacePalette _palette;

        [SetUp]
        public void SetUp()
        {
            _palette = ScriptableObject.CreateInstance<WorldSurfacePalette>();
            _paint = ScriptableObject.CreateInstance<TerrainPaintProfile>();
            SetPrivate(_paint, "surfacePalette", _palette);
        }

        [TearDown]
        public void TearDown()
        {
            Object.DestroyImmediate(_paint);
            Object.DestroyImmediate(_palette);
        }

        [Test]
        public void Validate_RejectsMissingPalette()
        {
            SetPrivate(_paint, "surfacePalette", null);

            Assert.That(_paint.Validate(out var error), Is.False);
            Assert.That(error, Does.Contain("surface palette"));
        }

        [Test]
        public void Validate_RejectsNonPositiveAlgorithmVersion()
        {
            SetPrivate(_paint, "paintAlgorithmVersion", 0);

            Assert.That(_paint.Validate(out var error), Is.False);
            Assert.That(error, Does.Contain("algorithm version"));
        }

        [Test]
        public void Validate_RejectsDominantThresholdOutsideBounds()
        {
            SetPrivate(_paint, "biomeDominantThreshold", 0.2f);

            Assert.That(_paint.Validate(out var error), Is.False);
            Assert.That(error, Does.Contain("dominant threshold"));
        }

        [Test]
        public void Validate_RejectsMountainPaintMaskOutsideZeroToOne()
        {
            SetPrivate(_paint, "interiorMountainPaintMinMask", 1.4f);

            Assert.That(_paint.Validate(out var error), Is.False);
            Assert.That(error, Does.Contain("min mask"));
        }

        [Test]
        public void Validate_RejectsBorderFeatherAboveCeiling()
        {
            SetPrivate(_paint, "biomeBorderFeatherCells", 99);

            Assert.That(_paint.Validate(out var error), Is.False);
            Assert.That(error, Does.Contain("feather"));
        }

        [Test]
        public void Validate_AcceptsShippedValues()
        {
            SetPrivate(_paint, "paintAlgorithmVersion", 8);
            SetPrivate(_paint, "biomeBorderFeatherCells", 3);
            SetPrivate(_paint, "biomeDominantThreshold", 0.62f);
            SetPrivate(_paint, "interiorMountainPaintMinMask", 0.62f);

            Assert.That(_paint.Validate(out var error), Is.True, error);
        }

        [Test]
        public void Accessors_ClampRatherThanEchoOutOfRangeValues()
        {
            SetPrivate(_paint, "biomeBorderFeatherCells", 99);
            SetPrivate(_paint, "biomeDominantThreshold", 0.01f);
            SetPrivate(_paint, "interiorMountainPaintMinMask", 3f);

            Assert.That(_paint.BiomeBorderFeatherCells, Is.EqualTo(TerrainPaintProfile.MaxBiomeBorderFeatherCells));
            Assert.That(_paint.BiomeDominantThreshold, Is.EqualTo(TerrainPaintProfile.MinBiomeDominantThreshold));
            Assert.That(_paint.InteriorMountainPaintMinMask, Is.EqualTo(1f));
        }

        [Test]
        public void Fingerprint_ChangesWhenPaintPolicyChanges()
        {
            var generation = CreateGenerationProfile();
            var before = generation.ComputeFingerprint();

            SetPrivate(_paint, "biomeBorderFeatherCells", 9);

            Assert.That(generation.ComputeFingerprint(), Is.Not.EqualTo(before));
        }

        [Test]
        public void Fingerprint_ChangesWhenPaintProfileIsDetached()
        {
            var generation = CreateGenerationProfile();
            var attached = generation.ComputeFingerprint();

            SetPrivate(generation, "terrainPaint", null);

            Assert.That(generation.ComputeFingerprint(), Is.Not.EqualTo(attached));
        }

        [Test]
        public void Fingerprint_ChangesWhenCoastBandChanges()
        {
            var palette = ScriptableObject.CreateInstance<WorldBiomePalette>();
            var generation = CreateGenerationProfile();
            SetPrivate(generation, "biomes", palette);
            var before = generation.ComputeFingerprint();

            SetPrivate(palette, "oceanCoastBandWidthMeters", 96f);

            Assert.That(generation.ComputeFingerprint(), Is.Not.EqualTo(before));
            Object.DestroyImmediate(palette);
        }

        [Test]
        public void Fingerprint_ChangesWhenSurfaceMappingChanges()
        {
            var generation = CreateGenerationProfile();
            var before = generation.ComputeFingerprint();

            SetSingleMapping(_palette, "GrassGreen", 7);

            Assert.That(generation.ComputeFingerprint(), Is.Not.EqualTo(before));
        }

        /// <summary>
        ///     Replaces the palette's mapping list with exactly one entry, through the serialized array
        ///     API — the palette's own list is private and pre-populated with 32 defaults.
        /// </summary>
        private static void SetSingleMapping(WorldSurfacePalette palette, string semantic, int layerIndex)
        {
            var serialized = new SerializedObject(palette);
            var mappings = serialized.FindProperty("mappings");
            Assert.That(mappings, Is.Not.Null);

            mappings.ClearArray();
            mappings.InsertArrayElementAtIndex(0);
            var entry = mappings.GetArrayElementAtIndex(0);
            entry.FindPropertyRelative("SemanticName").stringValue = semantic;
            entry.FindPropertyRelative("LayerIndex").intValue = layerIndex;
            entry.FindPropertyRelative("IsInfrastructure").boolValue = false;
            serialized.ApplyModifiedPropertiesWithoutUndo();
        }

        /// <summary>
        ///     A profile with only the paint half wired: enough to fingerprint the paint policy without
        ///     building a full world profile fixture.
        /// </summary>
        private WorldGenerationProfile CreateGenerationProfile()
        {
            var generation = ScriptableObject.CreateInstance<WorldGenerationProfile>();
            SetPrivate(generation, "terrainPaint", _paint);
            SetPrivate(generation, "surfaces", _palette);
            return generation;
        }

        private static void SetPrivate(Object target, string fieldName, object value)
        {
            var serialized = new SerializedObject(target);
            var property = serialized.FindProperty(fieldName);
            Assert.That(property, Is.Not.Null, $"'{fieldName}' not found on {target.GetType().Name}.");

            if (value == null)
                property.objectReferenceValue = null;
            else if (value is int intValue)
                property.intValue = intValue;
            else if (value is float floatValue)
                property.floatValue = floatValue;
            else if (value is Object objectValue)
                property.objectReferenceValue = objectValue;
            else
                Assert.Fail($"Unsupported value type {value.GetType().Name} for '{fieldName}'.");

            serialized.ApplyModifiedPropertiesWithoutUndo();
        }
    }
}
#endif
