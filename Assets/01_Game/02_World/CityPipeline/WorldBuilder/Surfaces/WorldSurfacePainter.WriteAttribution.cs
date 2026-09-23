using System;
using System.Threading;
using UnityEngine;
#if UNITY_EDITOR
using System.IO;
#endif

namespace Zombera.World.CityPipeline.WorldBuilder
{
    /// <summary>
    ///     The top-level branches of a texel's surface accumulation. Attribution is by PATH, not just by
    ///     layer, because a layer index alone cannot answer "who painted this".
    /// </summary>
    /// <remarks>
    ///     WHY THIS EXISTS. Measuring the alphamap under a camera found ELEVEN layers present over a
    ///     coastline with no dominant surface, and the dark patches in that view were rock albedos
    ///     (CliffDark, WetRock, CliffPink, CliffBright) sitting on a beach. The per-layer tally could not say
    ///     which code path put them there, so every candidate fix was a guess - and one of those guesses was
    ///     already wrong once.
    ///     <para>
    ///     The matrix is STATIC and the increments are atomic, because the direct-write painters
    ///     (<see cref="CoastalSurfaceBlendUtility"/>, <see cref="CityPadSeawardSurfaceStamp"/>) are static
    ///     utilities and the tile workers run in parallel. It is deliberately available in ALL builds: the
    ///     hooks sit in runtime code, so an editor-only API would not compile. Only the report file is
    ///     editor-only.
    ///     </para>
    /// </remarks>
    public enum PaintWritePath
    {
        Unknown = 0,

        /// <summary>The authored biome surface stack, including its border feather.</summary>
        BiomeStack = 1,

        /// <summary>Ocean/shore coastal sand resolution inside the painter's own accumulator.</summary>
        CoastalSand = 2,

        /// <summary>The two inland-water fixes: beach-sand block and river sand.</summary>
        InlandWater = 3,

        /// <summary>Elevation bands, rock tiers and the mid-rock accent.</summary>
        ElevationOverlay = 4,

        /// <summary>The map-edge coastal overlay.</summary>
        EdgeCoastal = 5,

        /// <summary>
        ///     <see cref="CoastalSurfaceBlendUtility"/> - a SECOND painter that writes straight into the
        ///     alphamap and is invisible to every profile knob and to the biome blend floor.
        /// </summary>
        CoastalBlend = 6,

        /// <summary>The coastal city-pad quay rock strip.</summary>
        QuayStamp = 7
    }

    public sealed partial class WorldSurfacePainter
    {
        /// <summary>Path slots; one row of the attribution matrix each.</summary>
        private const int WritePathCount = 8;

        /// <summary>
        ///     The path currently depositing. <c>[ThreadStatic]</c> because the tile workers paint in
        ///     parallel and each needs its own; a plain field would have one worker attributing another
        ///     worker's writes.
        /// </summary>
        [ThreadStatic] private static PaintWritePath _currentWritePath;

        /// <summary>Texels each (path, layer) pair received. Atomic increments, read on the main thread.</summary>
        private static long[] _writeAttribution;

        private static void EnterWritePath(PaintWritePath path) => _currentWritePath = path;

        /// <summary>Counts a deposit made through the painter's own <c>AddLayer</c> route.</summary>
        private void TallyPathWrite(int layer) => TallyExternalWrite(layer, _currentWritePath);

        /// <summary>
        ///     Counts a deposit from ANY writer, including the direct-write painters that bypass
        ///     <c>AddLayer</c>. Public and static so <see cref="CoastalSurfaceBlendUtility"/> and
        ///     <see cref="CityPadSeawardSurfaceStamp"/> can be counted instead of silently missing.
        /// </summary>
        public static void TallyExternalWrite(int layer, PaintWritePath path)
        {
            var matrix = _writeAttribution;
            if (matrix == null || layer < 0)
                return;
            var slot = (int)path;
            if (slot < 0 || slot >= WritePathCount)
                slot = 0;
            var perPath = matrix.Length / WritePathCount;
            if (layer >= perPath)
                return;
            Interlocked.Increment(ref matrix[slot * perPath + layer]);
        }

        private void ResetWriteAttribution(int layerCount)
        {
            var needed = WritePathCount * Mathf.Max(1, layerCount);
            var fresh = new long[needed];
            // Swap rather than clear: a worker from a previous session could still be mid-increment.
            Interlocked.Exchange(ref _writeAttribution, fresh);
        }

        /// <summary>
        ///     Writes the per-path attribution to <c>artifacts/paint-attribution.txt</c> so it can be read
        ///     with local file tools rather than scraped out of Editor.log.
        /// </summary>
        private void WriteAttributionReport(string context)
        {
#if UNITY_EDITOR
            var matrix = _writeAttribution;
            if (matrix == null)
                return;
            try
            {
                var root = Directory.GetParent(Application.dataPath);
                var dir = Path.Combine(root != null ? root.FullName : Application.dataPath, "artifacts");
                Directory.CreateDirectory(dir);
                var perPath = matrix.Length / WritePathCount;
                var builder = new System.Text.StringBuilder();
                builder.AppendLine("context=" + context);
                builder.AppendLine("Each row is a top-level accumulation path; each entry counts TEXEL DEPOSITS.");
                builder.AppendLine("Rows now cover the direct-write painters too (CoastalBlend, QuayStamp).");
                builder.AppendLine();
                for (var p = 0; p < WritePathCount; p++)
                {
                    builder.AppendLine("PATH " + (PaintWritePath)p);
                    var any = false;
                    for (var layer = 0; layer < perPath; layer++)
                    {
                        var count = matrix[p * perPath + layer];
                        if (count == 0)
                            continue;
                        any = true;
                        builder.AppendLine("    " + layer + ":" + ResolveLayerSemanticName(layer) + " = " + count);
                    }

                    if (!any)
                        builder.AppendLine("    (nothing)");
                }

                File.WriteAllText(Path.Combine(dir, "paint-attribution.txt"), builder.ToString());
            }
            catch (System.Exception exception)
            {
                Debug.LogWarning("[WorldSurfacePainter] attribution report failed: " + exception.Message);
            }
#endif
        }
    }
}
