// K1 defect model tests (PLAN §8.7 / B2 step 1): legacy BuildPiece scan vs marker-only selection.
using System;
using System.Collections.Generic;
using NUnit.Framework;
using Zombera.Building;

namespace Zombera.Tests.Building
{
    public sealed class LegacySaveSelectionTests
    {
        private const int ChunkCount = 158;
        private const int PlayerPieceCount = 4;

        [Test]
        public void LegacySelector_PicksChunkObjects_DocumentsK1Defect()
        {
            // EXPECT-FAIL CONTROL MODEL: this is the behaviour the fix must remove. The legacy
            // selector matches BuildPiece on streamer children too, so it sees 158 chunk proxies
            // plus the player pieces - exactly the defect B2 step 1 pins down.
            var objects = BuildScene(out var playerIndices);
            var legacy = LegacySaveSelection.SelectLegacy(objects);

            Assert.That(legacy.Length, Is.EqualTo(ChunkCount + PlayerPieceCount));
            Assert.That(legacy[0], Is.EqualTo(0), "the first chunk proxy is selected by the legacy scan");
            Assert.That(Array.IndexOf(legacy, playerIndices[0]), Is.GreaterThanOrEqualTo(0));
        }

        [Test]
        public void FixedSelector_PicksExactlyThePlayerPieces()
        {
            var objects = BuildScene(out var playerIndices);
            var fixedSelection = LegacySaveSelection.SelectFixed(objects);

            CollectionAssert.AreEqual(playerIndices, fixedSelection);
        }

        [Test]
        public void FixedSelector_UsesTheMarkerNotBuildPiece()
        {
            var objects = new List<LegacySceneObject>
            {
                new LegacySceneObject("chunk_proxy", true, false, true),
                new LegacySceneObject("old_piece", true, false, false),
                new LegacySceneObject("marker_only", false, true, false),
                new LegacySceneObject("marker_under_streamer", true, true, true)
            };

            CollectionAssert.AreEqual(new[] { 0, 1, 3 }, LegacySaveSelection.SelectLegacy(objects));
            CollectionAssert.AreEqual(new[] { 2 }, LegacySaveSelection.SelectFixed(objects));
        }

        [Test]
        public void FixedSelectorNeverPicksUnderStreamerRoot()
        {
            var objects = new List<LegacySceneObject>
            {
                new LegacySceneObject("chunk_with_marker", true, true, true),
                new LegacySceneObject("player_piece", true, true, false)
            };

            var fixedSelection = LegacySaveSelection.SelectFixed(objects);

            CollectionAssert.AreEqual(new[] { 1 }, fixedSelection);
        }

        [Test]
        public void SelectReturnsBothViews()
        {
            var objects = BuildScene(out var playerIndices);
            var result = LegacySaveSelection.Select(objects);

            Assert.That(result.Legacy.Length, Is.EqualTo(ChunkCount + PlayerPieceCount));
            CollectionAssert.AreEqual(playerIndices, result.Fixed);
        }

        [Test]
        public void EmptySceneReturnsEmptySelections()
        {
            var result = LegacySaveSelection.Select(new List<LegacySceneObject>());

            Assert.That(result.Legacy.Length, Is.EqualTo(0));
            Assert.That(result.Fixed.Length, Is.EqualTo(0));
        }

        [Test]
        public void NullSceneThrows()
        {
            Assert.Throws<ArgumentNullException>(() => LegacySaveSelection.Select(null));
        }

        private static List<LegacySceneObject> BuildScene(out int[] playerIndices)
        {
            var objects = new List<LegacySceneObject>(ChunkCount + PlayerPieceCount);
            for (var i = 0; i < ChunkCount; i++)
            {
                objects.Add(new LegacySceneObject("chunk_" + i, true, false, true));
            }

            playerIndices = new int[PlayerPieceCount];
            for (var i = 0; i < PlayerPieceCount; i++)
            {
                playerIndices[i] = objects.Count;
                objects.Add(new LegacySceneObject("player_piece_" + i, true, true, false));
            }

            return objects;
        }
    }
}
