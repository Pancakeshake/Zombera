// K1 defect model (PLAN §8.7 / B2 step 1): legacy BuildPiece scan versus marker-only selection.
using System;
using System.Collections.Generic;

namespace Zombera.Building
{
    /// <summary>One scene object the save selector sees.</summary>
    public readonly struct LegacySceneObject
    {
        public readonly string Name;
        public readonly bool HasBuildPiece;
        public readonly bool HasPlayerStructureMarker;

        /// <summary>True for pooled/streamed world chunk children (never clear or destroy them).</summary>
        public readonly bool UnderStreamerRoot;

        public LegacySceneObject(
            string name,
            bool hasBuildPiece,
            bool hasPlayerStructureMarker,
            bool underStreamerRoot)
        {
            Name = name ?? string.Empty;
            HasBuildPiece = hasBuildPiece;
            HasPlayerStructureMarker = hasPlayerStructureMarker;
            UnderStreamerRoot = underStreamerRoot;
        }
    }

    /// <summary>Indices selected by each selector, in input order.</summary>
    public readonly struct LegacySelectionResult
    {
        public readonly int[] Legacy;

        public readonly int[] Fixed;

        public LegacySelectionResult(int[] legacy, int[] fixedSelection)
        {
            Legacy = legacy;
            Fixed = fixedSelection;
        }
    }

    /// <summary>
    /// The pure model of the K1 selection defect. The LEGACY selector matches every object that
    /// carries <c>BuildPiece</c> — including the chunk proxies under world streamer roots. The
    /// FIXED selector matches <c>PlayerStructure</c> only and never an object under a streamer root.
    /// </summary>
    public static class LegacySaveSelection
    {
        /// <summary>Objects the legacy selector picks: all with a BuildPiece, chunks included.</summary>
        public static int[] SelectLegacy(IReadOnlyList<LegacySceneObject> objects)
        {
            return Select(objects, true);
        }

        /// <summary>Objects the fixed selector picks: PlayerStructure marker only, never streamer children.</summary>
        public static int[] SelectFixed(IReadOnlyList<LegacySceneObject> objects)
        {
            return Select(objects, false);
        }

        public static LegacySelectionResult Select(IReadOnlyList<LegacySceneObject> objects)
        {
            return new LegacySelectionResult(SelectLegacy(objects), SelectFixed(objects));
        }

        private static int[] Select(IReadOnlyList<LegacySceneObject> objects, bool legacy)
        {
            if (objects == null)
            {
                throw new ArgumentNullException(nameof(objects));
            }

            var selected = new List<int>(objects.Count);
            for (var i = 0; i < objects.Count; i++)
            {
                var candidate = objects[i];
                var matches = legacy
                    ? candidate.HasBuildPiece
                    : candidate.HasPlayerStructureMarker && !candidate.UnderStreamerRoot;
                if (matches)
                {
                    selected.Add(i);
                }
            }

            return selected.ToArray();
        }
    }
}
