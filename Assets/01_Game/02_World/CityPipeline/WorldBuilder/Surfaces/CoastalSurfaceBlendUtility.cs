using UnityEngine;
namespace Zombera.World.CityPipeline.WorldBuilder
{
    /// <summary>
    /// Static coastal blend math for ocean shores — testable without MonoBehaviour.
    /// Suppress-then-add keeps pre-normalize alphamap sums within budget.
    /// </summary>
    public static class CoastalSurfaceBlendUtility
    {
        public const float BeachSoftMin = 0.22f;
        public const float BeachSoftFull = 0.72f;
        public const float MaxPreNormalizeSum = 2.5f;
        public const float CoastalOverlayBudget = 1.15f;
        public const float PerLayerCapScale = 0.55f;

        /// <summary>Depth over which the forced wet-sand carpet fades out on a submerged sea floor (meters).</summary>
        public const float SubmergedWetFadeDepthMeters = 12f;

        /// <summary>Height above sea level the forced wet sand reaches, in metres. Just the waterline.</summary>
        public const float WetWaterlineBandMeters = 0.6f;
        public struct CoastalLayerIndices
        {
            public int Sand;
            public int Sand01;
            public int WetSand;
            public int RiverSand;
            public int WetRock;
            public int BlackSand;
            public int CliffBright;
            public int CliffDark;
            public int CliffPink;
            public int CliffRed;
            public int Dirt;
            public int GrassGreen;
            public int GrassYellow;
            public int Grass;
            public int SparseGrass;
            public int MeadowGrass;
            public int DryForestFloor;
        }
        public struct CoastalBlendParams
        {
            public float CoastalT;
            public float Slope;
            public float WaterDist;
            public float EdgeDist;
            public float ElevAbove;
            public float Moisture;
            public float MacroNoise;
            public float DetailNoise;
            public bool PreferWet;
            public bool PreferBlackSand;
            public bool PreferRedCliff;
            public bool PreferDryDesert;
            /// <summary>
            /// Signed shoreline shelter: negative = exposed headland, positive = sheltered cove, 0 = no
            /// opinion. Only this distinguishes a point from a bay; slope alone cannot.
            /// </summary>
            public float Shelter;
            /// <summary>Dry beach sand layer. Zero or negative falls back to <see cref="CoastalLayerIndices.Sand"/>.</summary>
            public int DrySandLayer;
            /// <summary>Waterline sand layer. Zero or negative falls back to <see cref="CoastalLayerIndices.WetSand"/>.</summary>
            public int WetSandLayer;
            /// <summary>Black sand layer. Zero or negative falls back to <see cref="CoastalLayerIndices.BlackSand"/>.</summary>
            public int BlackSandLayer;
            /// <summary>
            /// How completely this stretch of coast has NO beach: 0 = beach allowed, 1 = no beach at all.
            /// Zero is the "no opinion" default on purpose - a struct field cannot default to the
            /// beach-allowed value of 1, so absence is expressed as the additive case instead.
            /// </summary>
            public float BeachAbsence;
            /// <summary>
            ///     Strength of the beach CLUSTER covering this cell, 0..1. Absence and cluster are not
            ///     interchangeable: absence is 0 both inside a full cluster and on the deep sea floor, where
            ///     no gate applies at all, so the cluster fill needs the mask stated positively.
            /// </summary>
            public float BeachCluster;
        }
        public struct BeachStrengthArgs
        {
            public float ShoreWeight;
            public float Elev;
            public float SeaLevel;
            public float WaterDist;
            public WorldWaterClass WaterClass;
            public string DominantId;
            public bool NearOceanCoast;
            public float OceanBeachMaxWaterDistanceMeters;
            public float BeachMaxElevationAboveSea;
            public float BeachInlandBlendMeters;
            public float EdgeDistMeters;
            public float OceanCoastStripWidthMeters;
        }
        public static float ComputeBeachStrength(in BeachStrengthArgs args)
        {
            var strip = Mathf.Max(40f, args.OceanCoastStripWidthMeters);
            var onMapEdgeCoast = args.NearOceanCoast || args.EdgeDistMeters <= strip;
            if (!onMapEdgeCoast)
                return 0f;
            var elevAbove = args.Elev - args.SeaLevel;
            var beachElevCap = Mathf.Max(0.5f, args.BeachMaxElevationAboveSea);
            var elevFactor = 1f - Mathf.Clamp01(elevAbove / beachElevCap);
            // Cliffs in the barrier strip stay rocky; only low shelves get sand.
            if (elevFactor <= 0.02f && elevAbove > beachElevCap)
                return 0f;
            var maxWaterDist = Mathf.Max(6f, args.OceanBeachMaxWaterDistanceMeters);
            var waterFade = Mathf.Clamp01(1f - args.WaterDist / maxWaterDist);
            var edgeFade = Mathf.Clamp01(1f - args.EdgeDistMeters / strip);
            var distFade = Mathf.Max(waterFade, edgeFade);
            if (distFade <= 0.01f)
                return 0f;
            var inland = Mathf.Max(4f, args.BeachInlandBlendMeters);
            var strength = args.ShoreWeight * distFade;
            if (args.DominantId is "Shore" or "Ocean")
                strength = Mathf.Max(strength, 0.55f * distFade);
            // Map-edge dry shoulder: drive sand from boundary distance, not hydrology alone.
            if (elevAbove <= beachElevCap)
            {
                var edgeProx = Mathf.Exp(-args.EdgeDistMeters / inland) * edgeFade;
                strength = Mathf.Max(strength, edgeProx * Mathf.Max(elevFactor, 0.35f) * 0.95f);
                if (waterFade > 0.01f)
                {
                    var waterProx = Mathf.Exp(-args.WaterDist / inland) * waterFade;
                    strength = Mathf.Max(strength, waterProx * elevFactor * 0.75f);
                }
            }
            else if (args.WaterClass == WorldWaterClass.None && args.WaterDist < maxWaterDist)
            {
                var proximity = Mathf.Exp(-args.WaterDist / inland) * waterFade;
                strength = Mathf.Max(strength, proximity * elevFactor * 0.45f * distFade);
            }
            return Mathf.Clamp01(strength);
        }
        public static float CoastalBlendFactor(float beachStrength)
        {
            var t = Mathf.InverseLerp(BeachSoftMin, BeachSoftFull, beachStrength);
            return t * t * (3f - 2f * t);
        }
        public static void SuppressCompetingLayers(
            float[,,] map,
            int z,
            int x,
            in CoastalLayerIndices layers,
            float suppressStrength)
        {
            var keep = 1f - Mathf.Clamp01(suppressStrength);
            if (keep >= 0.999f)
                return;
            ScaleLayer(map, z, x, layers.GrassGreen, keep);
            ScaleLayer(map, z, x, layers.GrassYellow, keep);
            ScaleLayer(map, z, x, layers.Grass, keep);
            ScaleLayer(map, z, x, layers.SparseGrass, keep);
            ScaleLayer(map, z, x, layers.MeadowGrass, keep);
            ScaleLayer(map, z, x, layers.DryForestFloor, keep);
            ScaleLayer(map, z, x, layers.Sand, keep);
            ScaleLayer(map, z, x, layers.Sand01, keep);
            ScaleLayer(map, z, x, layers.Dirt, keep);
        }
        public static void AccumulateCoastalLayers(
            float[,,] map,
            int z,
            int x,
            int layerCount,
            in CoastalLayerIndices layers,
            in CoastalBlendParams p)
        {
            if (p.CoastalT <= 0.02f)
                return;
            var t = Mathf.Clamp01(p.CoastalT);
            // Beach PRESENCE is a separate decision from beach strength. Without it every low coast gets
            // sand, because CoastalT is a smooth monotone of shore weight, distance and elevation with no
            // noise in it at all - the noise below only ever varied the MIX, never whether there is a beach.
            t *= 1f - Mathf.Clamp01(p.BeachAbsence);
            if (t <= 0.02f)
                return;
            if (t > 0.55f)
                t = Mathf.Min(t, CoastalOverlayBudget);
            else
                t = Mathf.Min(CoastalOverlayBudget, t * 0.92f);
            // Sand needs a slope it can settle on, but the window used to be so narrow (full at 6 deg, none
            // by 32) that a rugged coast only caught sand in the flattest pockets - which is what turned a
            // beach region into a scatter of blobs. A beach region should read as beach across its whole
            // frontage, so the window now opens earlier and closes later.
            var flat = Mathf.InverseLerp(40f, 10f, p.Slope);
            var midSlope = Mathf.Clamp01(Mathf.InverseLerp(18f, 28f, p.Slope) *
                                         (1f - Mathf.InverseLerp(28f, 38f, p.Slope)));
            var steep = Mathf.InverseLerp(18f, 42f, p.Slope);
            var wet = p.PreferWet
                ? Mathf.Clamp01(0.55f + Mathf.Exp(-p.WaterDist / 8f) * 0.45f)
                : Mathf.Clamp01(Mathf.Exp(-p.WaterDist / 8f));
            var macro = p.MacroNoise;
            var detail = p.DetailNoise;
            // Low-amplitude on purpose. These are the per-texel terms, and at their old amplitude
            // (Lerp(0.5,0.92,macro) on dry sand) they swung the sand by ~2x every 55 m, so even a beach
            // region came out mottled. Where a beach EXISTS is the presence gate's decision, made once at a
            // regional scale; these only take the hard edge off its interior.
            var dryBias = Mathf.Lerp(0.86f, 1f, detail) * Mathf.Lerp(0.74f, 1f, macro);
            var wetBias = wet * Mathf.Lerp(0.22f, 0.58f, 1f - macro * 0.65f);
            // Black sand is a BIOME surface, not a beach variant, so off a black-sand coast it is not painted
            // at all. The previous Lerp(0.05f, 0.2f, detail) floor laid a faint black tint along every coast
            // in the world - measured 10.2M cells, 27% of the map - while never once becoming dominant.
            var blackBias = p.PreferBlackSand ? Mathf.Lerp(0.25f, 0.55f, 1f - macro) : 0f;
            if (p.PreferDryDesert)
            {
                wetBias *= 0.35f;
                dryBias = Mathf.Min(1f, dryBias * 1.15f);
            }
            // PreferWet / waterline: bias toward WetSand over dry Sand.
            // Near sea level (elev → 0), force wet sand dominance for ocean biomes.
            // The wet strip is the WATERLINE, not the whole beach. Across 2.5 m this pinned wet sand and cut
            // dry sand to 30%, so a beach read as a wet ribbon with no sand body behind it - the "all wet
            // sand" measurement. Roughly a metre keeps a visible waterline and lets dry sand own the beach.
            var nearSeaElev = 1f - Mathf.Clamp01(Mathf.Max(0f, p.ElevAbove) / 1f);
            // THE WATERLINE IS WET; THE BEACH BEHIND IT IS NOT. PreferWet is true for every ocean-adjacent
            // cell, so this pinned WetSand to 0.72 AND halved dry sand across the entire frontage - which is
            // why a coast with 15% beach measured 14.9% WetSand and 0.4% Sand. Tying the pin to elevation
            // instead confines it to the waterline it describes, and lets dry sand own the beach.
            if (p.ElevAbove <= WetWaterlineBandMeters || p.WaterDist < 3f)
            {
                wetBias = Mathf.Max(wetBias, 0.72f);
                dryBias *= 0.45f;
            }
            if (nearSeaElev > 0.05f)
            {
                wetBias = Mathf.Max(wetBias, Mathf.Lerp(0.35f, 0.95f, nearSeaElev));
                dryBias *= Mathf.Lerp(1f, 0.55f, nearSeaElev);
                // Submerged margin: fade the forced wet carpet out with depth so the sea floor keeps
                // the backing biome's authored sand (DesertSand off the dry interior)
                // instead of one uniform WetSand ring around the whole map. The waterline itself is
                // untouched, so the wet strip stays wet.
                //
                // The previous expression did the OPPOSITE and could not have done otherwise:
                // depthFade is 1 at the waterline and 0 at depth, so Lerp(wetBias, wet, depthFade) REMOVED the
                // forced bias at the waterline and kept it at full strength on the deep floor - and lerping
                // toward `wet` cannot reduce anything anyway, because `wet` saturates to 1 for a submerged
                // cell (PreferWet is true for Ocean and WaterDist is 0 in water). Measured: 67% of the seabed
                // painted WetSand, which is the uniform ring this block exists to prevent.
                if (p.ElevAbove < 0f)
                {
                    var depthFade = 1f - Mathf.Clamp01(-p.ElevAbove / SubmergedWetFadeDepthMeters);
                    wetBias *= depthFade;
                    dryBias = Mathf.Min(1f, dryBias * Mathf.Lerp(1f, 2.2f, 1f - depthFade));
                }
            }
            var cap = PerLayerCapScale * t;
            var wetSandLayer = ResolveLayer(p.WetSandLayer, layers.WetSand);
            var drySandLayer = ResolveLayer(p.DrySandLayer, layers.Sand);
            var blackSandLayer = ResolveLayer(p.BlackSandLayer, layers.BlackSand);

            // Shelter shapes the shore: sand collects in coves, rock holds the exposed points. Slope cannot
            // express this - a flat exposed point and a flat sheltered bay have identical slope, which is why
            // the beach band used to paint ~28% CliffDark regardless of shape.
            // Shelter shapes a coast, but at a 0.2 floor it erased dry sand from every exposed point, so a
            // coast of alternating points and coves read as beads of sand. Shelter now biases the beach
            // rather than vetoing it; the presence gate is what decides whether there is a beach at all.
            var exposed = Mathf.Clamp01(-p.Shelter);
            var sheltered = Mathf.Clamp01(p.Shelter);
            wetBias *= Mathf.Lerp(1f, 0.75f, exposed);
            dryBias *= Mathf.Lerp(1f, 0.6f, exposed);
            wetBias = Mathf.Min(1f, wetBias * Mathf.Lerp(1f, 1.15f, sheltered));
            dryBias = Mathf.Min(1f, dryBias * Mathf.Lerp(1f, 1.25f, sheltered));

            // Waterline / spray
            Add(map, z, x, layerCount, wetSandLayer, Mathf.Min(cap, t * flat * wetBias * 0.85f));
            Add(map, z, x, layerCount, layers.WetRock, Mathf.Min(cap, t * Mathf.Max(steep * 0.55f, wetBias * 0.35f) * 0.45f));
            // Flat beach — dry sand only on gentle shelves (no sand carpet on cliffs).
            var drySand = t * flat * dryBias * (1f - wetBias * 0.45f);
            Add(map, z, x, layerCount, drySandLayer, Mathf.Min(cap, drySand * 0.85f));
            Add(map, z, x, layerCount, blackSandLayer, Mathf.Min(cap, drySand * blackBias));
            // Rocky shelf — yellow cliff accent
            var shelf = t * midSlope * Mathf.Lerp(0.45f, 0.9f, detail);
            shelf = SmoothMax(shelf, t * exposed * Mathf.Lerp(0.4f, 0.7f, detail), RockTermMergeBand);
            Add(map, z, x, layerCount, layers.CliffBright, Mathf.Min(cap, shelf * 0.55f));
            Add(map, z, x, layerCount, layers.CliffPink, Mathf.Min(cap, shelf * 0.4f));
            Add(map, z, x, layerCount, layers.WetRock, Mathf.Min(cap, shelf * wetBias * 0.25f));
            // Steep cliff, plus exposed shore regardless of steepness.
            var cliff = t * steep * Mathf.Lerp(0.5f, 1f, macro);
            cliff = SmoothMax(cliff, t * exposed * Mathf.Lerp(0.45f, 0.75f, macro), RockTermMergeBand);
            Add(map, z, x, layerCount, layers.CliffDark, Mathf.Min(cap, cliff * 0.55f));
            Add(map, z, x, layerCount, layers.CliffPink, Mathf.Min(cap, cliff * 0.25f));
            if (p.PreferRedCliff)
                Add(map, z, x, layerCount, layers.CliffRed, Mathf.Min(cap, cliff * 0.35f));
            Add(map, z, x, layerCount, layers.WetRock, Mathf.Min(cap, cliff * wetBias * 0.2f));

            // CLUSTER FILL - ADDED AFTER THE PER-LAYER CAP, DELIBERATELY. Everything above is a blend: it
            // competes with the biome's own ground through a per-texel contest of slope, shelter and noise,
            // which is why a beach kept coming out as a scatter of blobs and why raising any single term only
            // ever nudged it. A beach cluster is supposed to WIN the cell, so inside one the sand is filled
            // past the cap that exists to protect the biome. NormalizeNatural runs afterwards, so this is a
            // share of the cell rather than an absolute weight.
            var cluster = Mathf.Clamp01(p.BeachCluster);
            if (cluster <= 0.05f)
                return;
            Add(map, z, x, layerCount, drySandLayer, cluster * 0.85f);
            // Wet sand only within a metre of the waterline, so the cluster reads as sand with a wet hem.
            // KEYED TO ELEVATION, NOT DISTANCE: WaterDist measures ~0 across the whole beach band, so an
            // exponential falloff on it put the hem at full strength over the entire width and the beach
            // measured 55% wet sand against 9% sand.
            var hem = 1f - Mathf.Clamp01(p.ElevAbove / 0.8f);
            Add(map, z, x, layerCount, wetSandLayer, cluster * hem * 0.9f);
        }
        /// <summary>
        /// Per-call layer override. Unset (0, the struct default) and unresolved (negative) both fall
        /// back to the shared <see cref="CoastalLayerIndices"/> entry so existing callers keep working.
        /// </summary>
        private static int ResolveLayer(int overrideLayer, int fallback) =>
            overrideLayer > 0 ? overrideLayer : fallback;
        private static void ScaleLayer(float[,,] map, int z, int x, int layer, float keep)
        {
            if (layer < 0)
                return;
            map[z, x, layer] *= keep;
        }
        /// <summary>
        ///     Width of the band over which the two rock terms merge.
        /// </summary>
        /// <remarks>
        ///     WHY THE ROCK TERMS ARE MERGED RATHER THAN MAXED. Both the slope/shelf term and the
        ///     exposure term are products of noise-derived factors (`detail`, `macro`), and they were
        ///     combined with <c>Mathf.Max</c>. A max is continuous but its DERIVATIVE is not: where the two
        ///     terms cross, the surface has a crease, and because the crossing line follows noise the crease
        ///     wanders - which is what reads as a patchy, blobby rock-vs-sand edge. A quadratic smooth union
        ///     removes the crease and slightly FILLS the join (it exceeds the max by at most band/4), so the
        ///     design is preserved - rock still holds the exposed points and the steep faces - while the
        ///     transition becomes a gradient.
        /// </remarks>
        private const float RockTermMergeBand = 0.15f;

        /// <summary>
        ///     Quadratic smooth union. At <c>a == b</c> it returns <c>max + band/4</c>, so it fills the crease
        ///     rather than shaving the peak; away from the join it converges to <c>Mathf.Max</c> exactly.
        /// </summary>
        private static float SmoothMax(float a, float b, float band)
        {
            if (band <= 1e-4f)
                return Mathf.Max(a, b);
            var t = Mathf.Clamp01(0.5f + 0.5f * (b - a) / band);
            return Mathf.Lerp(a, b, t) + band * t * (1f - t);
        }

        private static void Add(float[,,] map, int z, int x, int layerCount, int layer, float amount)
        {
            if (amount <= 0f || layer < 0 || layer >= layerCount)
                return;
            if (layer >= WorldSurfacePalette.InfrastructureMinIndex &&
                layer <= WorldSurfacePalette.InfrastructureMaxIndex)
                return;
            map[z, x, layer] += amount;
            // Counted against its OWN path. This write bypasses WorldSurfacePainter.AddLayer, so without
            // this hook the coastal blend is invisible to the attribution census - which is exactly how a
            // whole second painter went unnoticed while every profile knob was being tuned.
            WorldSurfacePainter.TallyExternalWrite(layer, PaintWritePath.CoastalBlend);
        }
    }
}

