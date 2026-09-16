#if UNITY_EDITOR
// WorldProbeCatalog.CoastProfile.cs
// Coast-band sweep that prints the COMPOSED height next to the LIVE TERRAIN height for the same x.
//
// WHY: two earlier diagnoses of the flat beach shelf were made from code reading plus a probe that used
// its own noise seed, and both were wrong (neither 16 m field quantisation nor the wet-margin clamp
// moved the terrain). The missing instrument was a single table showing, for each x, what the coast
// algebra predicts AND what the built terrain actually is - so a mismatch points straight at the band
// responsible instead of at a hypothesis.
//
// Fidelity matters here. The generator builds its barrier noise from
// WorldSubsystemSeeds.Derive(session.Seed, session.ProfileVersion, Landforms) + EdgeBarrierSeedOffset,
// and its displacement per-edge draw from session.Seed. Seeding the noise with the world seed instead
// silently produces a plausible-looking sweep that does not describe the built world.

using System;
using System.Globalization;
using System.IO;
using System.Text;
using UnityEditor;
using UnityEngine;
using Zombera.World.CityPipeline.WorldBuilder;

namespace Zombera.Editor
{
    public static partial class WorldProbeCatalog
    {
        private const string LandformProfilePath =
            "Assets/02_Shared/ScriptableObjects/World/Profiles/LandformProfile.asset";

        /// <summary>Fallback when the live service is unavailable; must match WorldGenerationProfile.asset.</summary>
        private const int FallbackProfileVersion = 3;

        private const int WorldSeed = 1;
        private const float ProbeBoundsMinX = -1000f;
        private const float ProbeZ = 5000f;
        private const float ProbeSpanMeters = 12000f;
        private const float ProbeRingWidthMeters = 1000f;

        /// <summary>Representative inland raw height; only scales the falloff grade.</summary>
        private const float ProbeRawLandHeight = 30f;

        private static EditorJobResult RunCoastProfile(int sampleBudget)
        {
            var profile = AssetDatabase.LoadAssetAtPath<LandformProfile>(LandformProfilePath);
            if (profile == null)
                return EditorJobResult.Failure("LandformProfile not found at " + LandformProfilePath);

            var seedSource = string.Empty;
            var landformSeed = ResolveLandformSeed(out seedSource);
            var barrierSeed = landformSeed + profile.EdgeBarrierSeedOffset;
            var noise = new DeterministicNoise2D(barrierSeed);
            var displacement = OceanCoastDisplacement.Resolve(
                profile, ProbeRingWidthMeters, ProbeSpanMeters, WorldSeed);

            // Budget covers roughly two samples per printed row.
            var sampler = new TerrainGridSampler(Mathf.Max(200, sampleBudget));

            var builder = new StringBuilder();
            var layout = WorldMapBoundaryLayout.ResolveForSeed(WorldSeed, profile);
            builder.AppendLine("boundary layout (seed " + WorldSeed + "): West=" + layout.West +
                               " East=" + layout.East + " South=" + layout.South + " North=" + layout.North +
                               "   [forceOceanOnAllEdges=" + profile.ForceOceanOnAllEdges +
                               " oceanEdgeChance=" + profile.OceanEdgeChance.ToString("F2") + "]");
            builder.AppendLine("  A Mountains edge gets NO margin depression, NO cove flood and NO ocean coast " +
                               "profile - it is a straight barrier instead, which is why a map can have three " +
                               "coved edges and one straight one.");
            // Per-edge amplitude is rolled independently per side from the seed (0.55..1.45 of the authored
            // displacement), so one edge legitimately coming out straighter than the others is a roll, not a bug.
            builder.AppendLine("  per-edge displacement amplitude (x authored):");
            var sides = new[]
            {
                WorldMapEdgeSide.West, WorldMapEdgeSide.East,
                WorldMapEdgeSide.South, WorldMapEdgeSide.North
            };
            for (var s = 0; s < sides.Length; s++)
            {
                var amplitude = WorldMapBoundaryUtility.ResolvePerEdgeAmplitude(sides[s], in displacement);
                var offset = WorldMapBoundaryUtility.ResolveSideOffsetMeters(sides[s], in displacement);
                builder.AppendLine("    " + sides[s].ToString().PadRight(6) +
                                   " amplitude=" + amplitude.ToString("F3") +
                                   " (peak " + (amplitude * ProbeRingWidthMeters *
                                                displacement.DisplacementRingFraction)
                                       .ToString("F0", CultureInfo.InvariantCulture) + "m)" +
                                   " sideOffset=" + offset.ToString("F0", CultureInfo.InvariantCulture) + "m");
            }
            builder.AppendLine("worldSeed=" + WorldSeed + " landformSeed=" + landformSeed +
                               " (" + seedSource + ") barrierSeed=" + barrierSeed);
            builder.AppendLine("sampler: " + sampler.Describe());
            builder.AppendLine(
                "westAmplitude=" + WorldMapBoundaryUtility
                    .ResolvePerEdgeAmplitude(WorldMapEdgeSide.West, in displacement).ToString("F3") +
                " peakDisplacement=" +
                WorldMapBoundaryUtility.ResolvePeakDisplacementMeters(in displacement).ToString("F0") + "m" +
                " minWetMargin=" +
                WorldMapBoundaryUtility.ResolveMinWetMarginMeters(in displacement).ToString("F0") + "m" +
                " softness=" + displacement.WetMarginSoftnessRingFraction.ToString("F3"));
            builder.AppendLine(
                "stripWidthR=" + profile.OceanCoastStripWidthMeters.ToString("F0") +
                " barrierDepthR=" + profile.EdgeBarrierDepthMeters.ToString("F0") +
                " falloff=" + profile.CoastFalloffWidthMeters.ToString("F0") +
                " bands: trench<= " + profile.OceanOffshoreWidthMeters.ToString("F0") +
                " shelf<= " + (profile.OceanOffshoreWidthMeters + profile.OceanShoreShelfWidthMeters)
                    .ToString("F0") +
                " beach<= " + (profile.OceanOffshoreWidthMeters + profile.OceanShoreShelfWidthMeters +
                               profile.OceanBeachWidthMeters).ToString("F0") +
                " beachTop=" + profile.OceanBeachMaxElevationMeters.ToString("F0") + "m");
            builder.AppendLine();
            builder.AppendLine("   x   straight  warped    slope   predH  terrH   delta  band");

            var previousWarped = float.NaN;
            for (var x = ProbeBoundsMinX; x <= ProbeBoundsMinX + 150f; x += 3f)
            {
                var straight = x - ProbeBoundsMinX;
                var warped = WorldMapBoundaryUtility.WarpOceanEdgeDistance(
                    straight, x, ProbeZ, WorldMapEdgeSide.West, noise, in displacement);
                var slope = float.IsNaN(previousWarped) ? 0f : (warped - previousWarped) / 3f;
                previousWarped = warped;

                var blend = WorldMapBoundaryUtility.EvaluateOceanCoastBlend(
                    warped, profile.EdgeBarrierDepthMeters, profile.OceanCoastStripWidthMeters);
                var predicted = ComposeHeight(profile, noise, warped, blend);

                var terrainKnown = sampler.TrySampleHeight(x, ProbeZ, out var terrainHeight);
                builder.AppendLine(
                    x.ToString("F0", CultureInfo.InvariantCulture).PadLeft(5) +
                    straight.ToString("F1", CultureInfo.InvariantCulture).PadLeft(9) +
                    warped.ToString("F1", CultureInfo.InvariantCulture).PadLeft(8) +
                    slope.ToString("F2", CultureInfo.InvariantCulture).PadLeft(9) +
                    predicted.ToString("F2", CultureInfo.InvariantCulture).PadLeft(8) +
                    (terrainKnown
                        ? terrainHeight.ToString("F2", CultureInfo.InvariantCulture)
                        : "n/a").PadLeft(8) +
                    (straight - warped).ToString("F0", CultureInfo.InvariantCulture).PadLeft(8) +
                    "   " + DescribeBand(profile, warped));
            }

            builder.AppendLine();
            builder.AppendLine("sampler: " + sampler.Describe());
            return EditorJobResult.Success(builder.ToString());
        }

        /// <summary>
        ///     The seed the BUILT world actually used. Preferred source is the line
        ///     <c>CoastIterationLoop</c> publishes into <c>artifacts/coast-loop/last-step.txt</c> while the
        ///     plan is still alive, because a static probe cannot reach the plan afterwards (the runner
        ///     destroys its temporary window).
        ///     <para>
        ///     Deriving it from the world seed is only a last resort: <c>GenerateBaseLandformsStage</c>
        ///     reads <c>plan.SubsystemSeeds["landforms"]</c>, which is not always the derived value, and a
        ///     wrong seed yields a plausible sweep that describes a different world.
        ///     </para>
        /// </summary>
        private static int ResolveLandformSeed(out string source)
        {
            if (TryReadPublishedSeeds(out var published, out _, out var publishedSource))
            {
                source = publishedSource;
                return published;
            }

            source = "derived";
            var builder = UnityEngine.Object.FindFirstObjectByType<
                Zombera.World.Roads.CityPrefabRoadNetworkBuilder>(FindObjectsInactive.Include);
            var service = builder != null ? WorldBuilderStackProvisioner.TryGetForBuilder(builder) : null;
            var plan = service != null && service.Artifacts != null ? service.Artifacts.Plan : null;
            if (plan != null && plan.SubsystemSeeds != null &&
                plan.SubsystemSeeds.TryGetValue(WorldSubsystemSeeds.Landforms, out var liveSeed) &&
                liveSeed != 0)
            {
                source = "plan.SubsystemSeeds";
                return liveSeed;
            }

            var worldProfile = service != null ? service.Profile : null;
            var profileVersion = worldProfile != null ? worldProfile.ProfileVersion : FallbackProfileVersion;
            source = "derived(worldSeed=" + WorldSeed + ", profileVersion=" + profileVersion +
                     ", nothing published)";
            return WorldSubsystemSeeds.Derive(WorldSeed, profileVersion, WorldSubsystemSeeds.Landforms);
        }

        /// <summary>Reads the seed line the build step published. False when absent or unparsable.</summary>
        private static bool TryReadPublishedSeeds(
            out int landformSeed, out int barrierSeed, out string source)
        {
            landformSeed = 0;
            barrierSeed = 0;
            source = null;
            try
            {
                var path = Path.Combine(ArtifactsRoot, "coast-loop", "last-step.txt");
                if (!File.Exists(path))
                    return false;

                var lines = File.ReadAllLines(path);
                for (var i = 0; i < lines.Length; i++)
                {
                    if (!lines[i].StartsWith("worldSeed=", StringComparison.Ordinal))
                        continue;

                    var tokens = lines[i].Split(' ');
                    for (var t = 0; t < tokens.Length; t++)
                        ReadSeedToken(tokens[t], ref landformSeed, ref barrierSeed);

                    if (landformSeed == 0)
                        return false;

                    source = "published by CoastIterationLoop";
                    return true;
                }

                return false;
            }
            catch (Exception)
            {
                return false;
            }
        }

        private static void ReadSeedToken(string token, ref int landformSeed, ref int barrierSeed)
        {
            if (token.StartsWith("landformSeed=", StringComparison.Ordinal))
                int.TryParse(token.Substring("landformSeed=".Length), out landformSeed);
            else if (token.StartsWith("barrierSeed=", StringComparison.Ordinal))
                int.TryParse(token.Substring("barrierSeed=".Length), out barrierSeed);
        }

        private static string ArtifactsRoot
        {
            get
            {
                var parent = Directory.GetParent(Application.dataPath);
                return parent != null ? parent.FullName : Application.dataPath;
            }
        }

        /// <summary>
        /// Mirrors <c>LandformGenerator.Compose.ApplyOceanCoastHeights</c>: the falloff shape is kept, but
        /// the coast profile is only substituted where the blend gate is fully open.
        /// </summary>
        private static float ComposeHeight(
            LandformProfile profile, DeterministicNoise2D noise, float warped, float blend)
        {
            var falloff = WorldMapBoundaryUtility.EvaluateOceanCoastFalloff(
                ProbeRawLandHeight,
                0f,
                warped,
                profile.OceanCoastStripWidthMeters,
                profile.CoastFalloffWidthMeters,
                profile.EdgeBarrierDepthMeters,
                profile.OceanBeachMaxElevationMeters);
            if (blend < 1f)
                return falloff;

            return WorldMapBoundaryUtility.EvaluateOceanCoastHeight(new OceanCoastHeightParams
            {
                LandHeight = ProbeRawLandHeight,
                SeaLevel = 0f,
                EdgeDistanceMeters = warped,
                StripDepthMeters = profile.EdgeBarrierDepthMeters,
                OffshoreWidthMeters = profile.OceanOffshoreWidthMeters,
                ShoreShelfWidthMeters = profile.OceanShoreShelfWidthMeters,
                BeachWidthMeters = profile.OceanBeachWidthMeters,
                BeachMaxElevationMeters = profile.OceanBeachMaxElevationMeters,
                TrenchDepthMeters = profile.OceanTrenchDepthMeters,
                TrenchSteepness = profile.OceanTrenchSteepness,
                TrenchNoiseAmplitudeMeters = profile.OceanTrenchNoiseAmplitudeMeters,
                AlongEdgeMeters = 0f,
                WorldX = 0f,
                WorldZ = ProbeZ,
                ShelfOuterDepthMeters = profile.OceanShelfOuterDepthMeters,
                ShelfInnerDepthMeters = profile.OceanShelfInnerDepthMeters,
                ShelfReefNoiseScaleMeters = profile.OceanShelfReefNoiseScaleMeters,
                ShelfReefNoiseAmplitudeMeters = profile.OceanShelfReefNoiseAmplitudeMeters,
                ShelfReefCoverage = profile.OceanShelfReefCoverage,
                Noise = noise
            });
        }

        private static string DescribeBand(LandformProfile profile, float warped)
        {
            var offshoreEnd = profile.OceanOffshoreWidthMeters;
            var shoreEnd = offshoreEnd + profile.OceanShoreShelfWidthMeters;
            var beachEnd = shoreEnd + profile.OceanBeachWidthMeters;
            if (warped <= 0f)
                return "EDGE";
            if (warped <= offshoreEnd)
                return "trench";
            if (warped <= shoreEnd)
                return "shelf";
            if (warped <= beachEnd)
                return "beach";
            if (warped <= profile.OceanCoastStripWidthMeters)
                return "coastcore";
            return "falloff";
        }
    }
}
#endif
