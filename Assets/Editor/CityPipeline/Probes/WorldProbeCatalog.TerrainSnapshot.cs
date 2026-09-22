#if UNITY_EDITOR
// WorldProbeCatalog.TerrainSnapshot.cs
// A SNAPSHOT of the terrain around the water features, and a DIFF against it.
//
// WHY THIS EXISTS. Every other probe asks a question this codebase already has an opinion about. This pair exists for
// the case where the owner edits the terrain BY HAND and the rule behind the edit has to be recovered from the result:
//
//     terrain-snapshot   writes artifacts/probes/terrain-snapshot.csv (geometry + heights)
//     <owner sculpts the terrain in the Unity Terrain tools>
//     terrain-diff       re-reads the LIVE terrain and reports what moved, where, and by how much
//
// WHAT IT STORES, AND WHY THE GEOMETRY IS IN THE FILE. The snapshot carries the river spine, the lake ring, and the
// water level at every station - not just the heights. A domain reload wipes the in-memory hydrology plan, so a diff
// that needed the plan to work out an offset would be useless exactly when it is wanted. With the geometry inside the
// file the diff needs nothing but the terrain and the CSV.
//
// DO NOT REBUILD BETWEEN THE TWO RUNS. A world build regenerates the terrain and destroys the hand edit. Run the
// snapshot, edit, run the diff - nothing in between.

using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using UnityEngine;
using Zombera.World.CityPipeline.WorldBuilder;

namespace Zombera.Editor
{
    public static partial class WorldProbeCatalog
    {
        public const string TerrainSnapshotProbe = "terrain-snapshot";
        public const string TerrainDiffProbe = "terrain-diff";

        private const string TerrainSnapshotFile = "terrain-snapshot.csv";

        /// <summary>Stations along the river spine. The owner asked for points "all along" it.</summary>
        private const int SnapshotRiverStations = 240;

        /// <summary>Stations around the lake ring.</summary>
        private const int SnapshotLakeStations = 160;

        /// <summary>How far either side of the feature line the cross-sections reach, in metres.</summary>
        private const float SnapshotHalfSpanMeters = 80f;

        /// <summary>Samples across each section - 5 m apart at the production settings.</summary>
        private const int SnapshotAcrossSamples = 33;

        /// <summary>Arc length at the mouth end that is reported as the OCEAN join rather than as the reach.</summary>
        private const float SnapshotMouthMeters = 400f;

        /// <summary>Delta below this is float noise, not an edit.</summary>
        private const float SnapshotEditThresholdMeters = 0.05f;

        // ------------------------------------------------------------------ snapshot

        private static EditorJobResult RunTerrainSnapshot(int sampleBudget)
        {
            var sampler = new TerrainGridSampler(sampleBudget);
            var builder = new StringBuilder();
            if (!sampler.Supported)
                return EditorJobResult.Failure("sampler unsupported: " + sampler.UnsupportedReason, builder.ToString());

            if (!TryReadFeatureGeometry(builder, out var spine, out var lakeRing, out var waterLevels, out var lakeLevel))
                return EditorJobResult.Failure("no footprint plan: build the world to CarveWaterFeatures first",
                    builder.ToString());

            var rows = new StringBuilder();
            var counts = new int[3];

            AppendSpineSections(sampler, rows, spine, waterLevels, counts);
            AppendRingSections(sampler, rows, lakeRing, lakeLevel, counts);

            var path = Path.Combine(WorldProbeRunner.ProbeDirectory, TerrainSnapshotFile);
            try
            {
                File.WriteAllText(path, Header(spine, lakeRing, rows.ToString()));
            }
            catch (Exception exception)
            {
                return EditorJobResult.Failure("could not write snapshot: " + exception.Message, builder.ToString());
            }

            builder.Append("snapshot=").Append(path).AppendLine();
            builder.Append("riverSamples=").Append(counts[0])
                .Append("  mouthSamples=").Append(counts[1])
                .Append("  lakeSamples=").Append(counts[2]).AppendLine();
            builder.Append("spinePoints=").Append(spine.Count)
                .Append("  ringPoints=").Append(lakeRing.Count)
                .Append("  across=").Append(SnapshotAcrossSamples)
                .Append(" spanning +/-").Append(SnapshotHalfSpanMeters.ToString("F0")).AppendLine("m");
            builder.AppendLine("NOW EDIT THE TERRAIN, THEN RUN 'terrain-diff'. Do NOT rebuild in between - a build");
            builder.AppendLine("regenerates the terrain and the hand edit is gone.");
            builder.AppendLine(sampler.Describe());
            return EditorJobResult.Success(builder.ToString());
        }

        /// <summary>The header, the geometry, then every sample row.</summary>
        private static string Header(List<Vector2> spine, List<Vector2> ring, string rows)
        {
            var text = new StringBuilder();
            text.AppendLine("#zombera-terrain-snapshot v1");
            text.Append("#createdUtc=").AppendLine(DateTime.UtcNow.ToString("o", CultureInfo.InvariantCulture));
            text.Append("#halfSpan=").Append(SnapshotHalfSpanMeters.ToString("F1", CultureInfo.InvariantCulture))
                .Append(" across=").Append(SnapshotAcrossSamples)
                .Append(" mouthMeters=").Append(SnapshotMouthMeters.ToString("F0", CultureInfo.InvariantCulture))
                .AppendLine();
            text.AppendLine("#SPINE,index,x,z");
            for (var i = 0; i < spine.Count; i++)
                text.Append("SPINE,").Append(i).Append(',').Append(Csv(spine[i].x)).Append(',').AppendLine(Csv(spine[i].y));
            text.AppendLine("#RING,index,x,z");
            for (var i = 0; i < ring.Count; i++)
                text.Append("RING,").Append(i).Append(',').Append(Csv(ring[i].x)).Append(',').AppendLine(Csv(ring[i].y));
            text.AppendLine("#SAMPLE,feature,along,offset,x,z,height,waterY");
            text.Append(rows);
            return text.ToString();
        }

        private static string Csv(float value) => value.ToString("F3", CultureInfo.InvariantCulture);

        private static void AppendSpineSections(
            TerrainGridSampler sampler, StringBuilder rows, List<Vector2> spine, List<float> levels, int[] counts)
        {
            var total = PolylineLength(spine);
            var mouthFrom = total - SnapshotMouthMeters;
            for (var s = 0; s < SnapshotRiverStations && !sampler.Exhausted; s++)
            {
                var along = total * s / (SnapshotRiverStations - 1f);
                if (!TryPointAt(spine, along, out var centre, out var tangent))
                    continue;

                var level = LevelAt(spine, levels, along);
                var normal = new Vector2(-tangent.y, tangent.x);
                var feature = along >= mouthFrom ? "MOUTH" : "RIVER";
                AppendSection(sampler, rows, feature, along, centre, normal, level, counts);
            }
        }

        private static void AppendRingSections(
            TerrainGridSampler sampler, StringBuilder rows, List<Vector2> ring, float level, int[] counts)
        {
            if (ring.Count < 3)
                return;

            for (var s = 0; s < SnapshotLakeStations && !sampler.Exhausted; s++)
            {
                var t = s / (float)SnapshotLakeStations;
                var index = Mathf.Clamp(Mathf.FloorToInt(t * ring.Count), 0, ring.Count - 1);
                var next = (index + 1) % ring.Count;
                var centre = Vector2.Lerp(ring[index], ring[next], t * ring.Count - index);
                var tangent = (ring[next] - ring[index]).normalized;
                if (tangent.sqrMagnitude < 0.0001f)
                    continue;

                // Signed so NEGATIVE is inside the lake and POSITIVE is outside it - the direction that matters for
                // "keep the lake's own ground and cover its edge".
                var normal = new Vector2(tangent.y, -tangent.x);
                if (!IsInsideRing(ring, centre + normal * 5f))
                    normal = -normal;

                AppendSection(sampler, rows, "LAKE", t * PolylineLength(ring), centre, normal, level, counts);
            }
        }

        private static void AppendSection(
            TerrainGridSampler sampler, StringBuilder rows, string feature, float along,
            Vector2 centre, Vector2 normal, float waterY, int[] counts)
        {
            var slot = feature == "LAKE" ? 2 : feature == "MOUTH" ? 1 : 0;
            for (var k = 0; k < SnapshotAcrossSamples && !sampler.Exhausted; k++)
            {
                var offset = Mathf.Lerp(-SnapshotHalfSpanMeters, SnapshotHalfSpanMeters,
                    k / (SnapshotAcrossSamples - 1f));
                var p = centre + normal * offset;
                if (!sampler.TrySampleHeight(p.x, p.y, out var height))
                    continue;

                rows.Append("SAMPLE,").Append(feature).Append(',')
                    .Append(Csv(along)).Append(',').Append(Csv(offset)).Append(',')
                    .Append(Csv(p.x)).Append(',').Append(Csv(p.y)).Append(',')
                    .Append(Csv(height)).Append(',').AppendLine(Csv(waterY));
                counts[slot]++;
            }
        }

        // ------------------------------------------------------------------ diff

        private static EditorJobResult RunTerrainDiff(int sampleBudget)
        {
            var sampler = new TerrainGridSampler(sampleBudget);
            var builder = new StringBuilder();
            if (!sampler.Supported)
                return EditorJobResult.Failure("sampler unsupported: " + sampler.UnsupportedReason, builder.ToString());

            var path = Path.Combine(WorldProbeRunner.ProbeDirectory, TerrainSnapshotFile);
            if (!File.Exists(path))
                return EditorJobResult.Failure(
                    "no snapshot at " + path + " - run 'terrain-snapshot' BEFORE editing the terrain",
                    builder.ToString());

            List<Sample> samples;
            try
            {
                samples = ReadSnapshot(path);
            }
            catch (Exception exception)
            {
                return EditorJobResult.Failure("could not read snapshot: " + exception.Message, builder.ToString());
            }

            if (samples.Count == 0)
                return EditorJobResult.Failure("snapshot holds no samples", builder.ToString());

            var features = new List<string>();
            for (var i = 0; i < samples.Count; i++)
            {
                if (!features.Contains(samples[i].Feature))
                    features.Add(samples[i].Feature);
            }

            builder.Append("snapshot=").Append(path).AppendLine();
            builder.Append("samples=").Append(samples.Count).AppendLine();
            for (var f = 0; f < features.Count; f++)
                AppendFeatureDiff(builder, sampler, samples, features[f]);

            builder.AppendLine(sampler.Describe());
            return EditorJobResult.Success(builder.ToString());
        }

        private static void AppendFeatureDiff(
            StringBuilder builder, TerrainGridSampler sampler, List<Sample> samples, string feature)
        {
            var deltas = new float[SnapshotAcrossSamples];
            var counts = new int[SnapshotAcrossSamples];
            var offsets = new float[SnapshotAcrossSamples];
            var raised = new int[SnapshotAcrossSamples];
            var lowered = new int[SnapshotAcrossSamples];
            var biggestUp = new float[SnapshotAcrossSamples];
            var biggestDown = new float[SnapshotAcrossSamples];
            var depthBefore = new float[SnapshotAcrossSamples];
            var depthAfter = new float[SnapshotAcrossSamples];
            var movers = new List<Sample>();
            var edited = 0;
            float biggestRaise = 0f, biggestLower = 0f;
            var raiseAt = Vector2.zero;
            var lowerAt = Vector2.zero;
            var counted = 0;
            var sum = 0f;

            for (var i = 0; i < samples.Count && !sampler.Exhausted; i++)
            {
                var sample = samples[i];
                if (sample.Feature != feature)
                    continue;
                if (!sampler.TrySampleHeight(sample.X, sample.Z, out var height))
                    continue;

                var delta = height - sample.Height;
                counted++;
                sum += delta;
                var slot = Mathf.Clamp(Mathf.RoundToInt(
                    (sample.Offset + SnapshotHalfSpanMeters) / (SnapshotHalfSpanMeters * 2f) *
                    (SnapshotAcrossSamples - 1)), 0, SnapshotAcrossSamples - 1);
                deltas[slot] += delta;
                offsets[slot] = sample.Offset;
                counts[slot]++;
                if (delta > 0.05f)
                {
                    raised[slot]++;
                    if (delta > biggestUp[slot]) biggestUp[slot] = delta;
                }
                else if (delta < -0.05f)
                {
                    lowered[slot]++;
                    if (delta < biggestDown[slot]) biggestDown[slot] = delta;
                }

                // DEPTH BELOW THE WATER, before and after. This is the column that answers the question the profile
                // alone cannot: a constant DIG and a constant DEPTH look identical in a delta table and describe two
                // completely different rules. If the "after" column is flat, the edit targeted a bed depth; if the
                // delta column is flat, it targeted a lowering.
                depthBefore[slot] += sample.WaterY - sample.Height;
                depthAfter[slot] += sample.WaterY - height;

                if (Mathf.Abs(delta) > SnapshotEditThresholdMeters)
                {
                    edited++;
                    movers.Add(new Sample(sample.Feature, sample.Along, sample.Offset, sample.X, sample.Z,
                        delta, sample.WaterY));
                }

                if (delta > biggestRaise)
                {
                    biggestRaise = delta;
                    raiseAt = new Vector2(sample.X, sample.Z);
                }

                if (delta < biggestLower)
                {
                    biggestLower = delta;
                    lowerAt = new Vector2(sample.X, sample.Z);
                }
            }

            builder.Append("== ").Append(feature).Append(": ").Append(counted)
                .Append(" samples, ").Append(edited).Append(" edited (|delta| > ")
                .Append(SnapshotEditThresholdMeters.ToString("F2")).AppendLine("m)");
            if (counted == 0)
                return;

            builder.Append("   mean delta ").Append((sum / counted).ToString("+0.00;-0.00"))
                .Append("m   biggest raise ").Append(biggestRaise.ToString("+0.00;-0.00"))
                .Append("m at ").Append(raiseAt.ToString("F0"))
                .Append("   biggest lower ").Append(biggestLower.ToString("+0.00;-0.00"))
                .Append("m at ").Append(lowerAt.ToString("F0")).AppendLine();

            // THE SHAPE OF THE EDIT, which is the thing being reverse-engineered: how much ground moved at each
            // distance from the feature line. A rule that raises a bank by a constant amount and blends out to nothing
            // reads as a plateau in this table and a ramp at its edges.
            // A mislabelled column is worse than no column: this header has to say what the sign MEANS for the feature
            // it is printed under, or the lake's "inside" reads as the river's "left bank" and the rule gets reversed.
            builder.Append("   offset   meanDelta  depthBefore depthAfter  raised  lowered   maxUp    maxDown   samples   ")
                .AppendLine(
                    feature == "LAKE"
                        ? "(negative = INSIDE the lake, positive = outside it)"
                        : "(negative and positive are the two banks of the spine)");
            for (var k = 0; k < SnapshotAcrossSamples; k++)
            {
                if (counts[k] == 0)
                    continue;
                var n = (float)counts[k];
                builder.Append("   ").Append(offsets[k].ToString("+0;-0").PadLeft(6))
                    .Append("   ").Append((deltas[k] / n).ToString("+0.00;-0.00").PadLeft(9))
                    .Append("   ").Append((depthBefore[k] / n).ToString("+0.00;-0.00").PadLeft(11))
                    .Append("   ").Append((depthAfter[k] / n).ToString("+0.00;-0.00").PadLeft(10))
                    .Append("   ").Append(raised[k].ToString().PadLeft(6))
                    .Append("   ").Append(lowered[k].ToString().PadLeft(7))
                    .Append("   ").Append(biggestUp[k].ToString("+0.0;-0.0").PadLeft(7))
                    .Append("   ").Append(biggestDown[k].ToString("+0.0;-0.0").PadLeft(8))
                    .Append("   ").Append(counts[k]).AppendLine();
            }

            // WHERE THE BIG MOVES ARE, which is the other half of the rule: a uniform deepening and a handful of
            // sculpted spots have the same mean and completely different fixes.
            movers.Sort((a, b) => Mathf.Abs(b.Height).CompareTo(Mathf.Abs(a.Height)));
            builder.AppendLine("   biggest moves (|delta| desc): along, offset, delta, xz");
            for (var m = 0; m < movers.Count && m < 14; m++)
            {
                var move = movers[m];
                builder.Append("     along=").Append(move.Along.ToString("F0").PadLeft(5))
                    .Append("  offset=").Append(move.Offset.ToString("+0;-0").PadLeft(5))
                    .Append("  delta=").Append(move.Height.ToString("+0.00;-0.00").PadLeft(8))
                    .Append("   at ").Append(move.X.ToString("F0")).Append(',').AppendLine(move.Z.ToString("F0"));
            }
        }

        private readonly struct Sample
        {
            public readonly string Feature;
            public readonly float Along;
            public readonly float Offset;
            public readonly float X;
            public readonly float Z;
            public readonly float Height;
            public readonly float WaterY;

            public Sample(string feature, float along, float offset, float x, float z, float height, float waterY)
            {
                Feature = feature;
                Along = along;
                Offset = offset;
                X = x;
                Z = z;
                Height = height;
                WaterY = waterY;
            }
        }

        private static List<Sample> ReadSnapshot(string path)
        {
            var samples = new List<Sample>(16384);
            var lines = File.ReadAllLines(path);
            for (var i = 0; i < lines.Length; i++)
            {
                var line = lines[i];
                if (line.Length == 0 || line[0] == '#')
                    continue;
                if (!line.StartsWith("SAMPLE,", StringComparison.Ordinal))
                    continue;

                var parts = line.Split(',');
                if (parts.Length < 8)
                    continue;
                samples.Add(new Sample(
                    parts[1], Parse(parts[2]), Parse(parts[3]), Parse(parts[4]), Parse(parts[5]),
                    Parse(parts[6]), Parse(parts[7])));
            }

            return samples;
        }

        private static float Parse(string text) =>
            float.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out var value) ? value : 0f;

        // ------------------------------------------------------------------ geometry helpers

        /// <summary>The live river spine, lake ring and their levels, or false when there is no plan.</summary>
        private static bool TryReadFeatureGeometry(
            StringBuilder builder, out List<Vector2> spine, out List<Vector2> ring,
            out List<float> levels, out float lakeLevel)
        {
            spine = new List<Vector2>(256);
            ring = new List<Vector2>(64);
            levels = new List<float>(256);
            lakeLevel = 0f;

            var service = UnityEngine.Object.FindFirstObjectByType<WorldBuilderService>(
                UnityEngine.FindObjectsInactive.Include);
            var plan = service != null && service.Artifacts != null ? service.Artifacts.Hydrology : null;
            var footprint = plan?.FootprintPlan;
            if (footprint == null)
                return false;

            for (var f = 0; f < footprint.Features.Count; f++)
            {
                var feature = footprint.Features[f];
                if (feature?.Points == null || !feature.IsRiver || feature.Points.Count < 2)
                    continue;

                for (var p = 0; p < feature.Points.Count; p++)
                {
                    spine.Add(feature.Points[p].CenterXZ);
                    levels.Add(feature.Points[p].SurfaceWorldY);
                }

                break;
            }

            if (plan.Lakes != null && plan.Lakes.Length > 0 && plan.Lakes[0]?.OutlineXZ != null)
            {
                ring.AddRange(plan.Lakes[0].OutlineXZ);
                lakeLevel = plan.Lakes[0].SurfaceWorldY;
            }

            if (spine.Count == 0)
            {
                builder.AppendLine("no river feature in the footprint plan");
                return false;
            }

            return true;
        }

        private static float PolylineLength(List<Vector2> points)
        {
            var length = 0f;
            for (var i = 1; i < points.Count; i++)
                length += Vector2.Distance(points[i - 1], points[i]);
            return length;
        }

        /// <summary>Point and unit tangent at an arc length along a polyline.</summary>
        private static bool TryPointAt(List<Vector2> points, float along, out Vector2 point, out Vector2 tangent)
        {
            point = Vector2.zero;
            tangent = Vector2.right;
            var travelled = 0f;
            for (var i = 1; i < points.Count; i++)
            {
                var segment = Vector2.Distance(points[i - 1], points[i]);
                if (segment <= 0.0001f)
                    continue;
                if (travelled + segment < along && i < points.Count - 1)
                {
                    travelled += segment;
                    continue;
                }

                var t = Mathf.Clamp01((along - travelled) / segment);
                point = Vector2.Lerp(points[i - 1], points[i], t);
                tangent = (points[i] - points[i - 1]).normalized;
                return true;
            }

            return false;
        }

        /// <summary>Water level at an arc length along the spine, interpolated between the two controls it falls between.</summary>
        private static float LevelAt(List<Vector2> points, List<float> levels, float along)
        {
            var travelled = 0f;
            for (var i = 1; i < points.Count && i < levels.Count; i++)
            {
                var segment = Vector2.Distance(points[i - 1], points[i]);
                if (travelled + segment < along && i < points.Count - 1)
                {
                    travelled += segment;
                    continue;
                }

                var t = segment <= 0.0001f ? 0f : Mathf.Clamp01((along - travelled) / segment);
                return Mathf.Lerp(levels[i - 1], levels[i], t);
            }

            return levels[levels.Count - 1];
        }

        /// <summary>Even-odd containment, so a ring normal can be pointed INTO the lake without knowing its winding.</summary>
        private static bool IsInsideRing(List<Vector2> ring, Vector2 point)
        {
            var inside = false;
            for (int i = 0, j = ring.Count - 1; i < ring.Count; j = i++)
            {
                if ((ring[i].y > point.y) == (ring[j].y > point.y))
                    continue;
                var x = (ring[j].x - ring[i].x) * (point.y - ring[i].y) / (ring[j].y - ring[i].y) + ring[i].x;
                if (point.x < x)
                    inside = !inside;
            }

            return inside;
        }
    }
}
#endif
