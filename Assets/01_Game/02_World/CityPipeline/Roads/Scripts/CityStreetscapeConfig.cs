using System;
using UnityEngine;
using Zombera.World.City;

namespace Zombera.World.Roads
{
    /// <summary>
    ///     One placeable fence prefab and the shades it may be built in.
    /// </summary>
    [Serializable]
    public struct FenceStyleVariant
    {
        public GameObject prefab;

        [Tooltip("Slot-0 material options for THIS prefab - Colorbond colours on a sheet " +
                 "panel, stain tones on a paling panel. One is chosen per named area. " +
                 "Leave empty to use the prefab's own slot-0 material.")]
        public Material[] shades;

        [Tooltip("Post placed at the far end of every fence run, so a run never ends bare and " +
                 "two runs meeting at a corner land post-to-post instead of panel-to-panel.")]
        public GameObject endPostPrefab;

        [Tooltip("Spread a run's leftover length across EVERY piece instead of dumping it into " +
                 "one squashed piece at the end. Off by default (existing styles keep their " +
                 "behaviour). Turn ON for a style whose modules are visibly structured - brick " +
                 "courses, railing bars - because a 3 m module compressed into 1 m crams 25 bars " +
                 "into a third of the space and reads as a mistake. A park perimeter a few hundred " +
                 "metres long spreads the same leftover as a sub-1% stretch, which is invisible.")]
        public bool stretchRunToFit;

        [Tooltip("Leave a pedestrian/vehicle opening in the middle of every LOT EDGE this style " +
                 "fences, with a post standing on each side of it. Off by default: a gap in every " +
                 "edge of every lot suits an industrial yard, which needs access, and reads as a " +
                 "broken fence in a residential backyard. Width comes from " +
                 "districtEntranceWidthMeters, so both opening kinds stay one number. A side too " +
                 "short to keep two whole modules either side of the gap is fenced unbroken.")]
        public bool edgeOpenings;
    }

    /// <summary>
    ///     One fence style rule: which districts it applies to, and the prefabs it may use.
    /// </summary>
    [Serializable]
    public struct FenceStyleRule
    {
        [Tooltip("Districts this rule applies to. The FIRST rule whose list contains the " +
                 "area's district wins, so order matters when lists overlap.")]
        public CityDistrictType[] districts;

        [Tooltip("Candidate variants for this rule. ONE is chosen per named area, " +
                 "deterministically from the city seed - so a single suburb reads as one " +
                 "fence style while the city as a whole varies.")]
        public FenceStyleVariant[] variants;
    }

    /// <summary>
    ///     A resolved fence choice for one named area: which prefab, and in which shade.
    /// </summary>
    public readonly struct FenceChoice
    {
        public readonly GameObject Prefab;

        /// <summary>Slot-0 material override, or null to keep the prefab's own.</summary>
        public readonly Material Shade;

        /// <summary>Post placed at the far end of each run, or null for none.</summary>
        public readonly GameObject EndPost;

        /// <summary>
        ///     When true the run spreads its leftover across every piece rather than
        ///     squashing one piece. See <see cref="FenceStyleVariant.stretchRunToFit"/>.
        /// </summary>
        public readonly bool StretchToFit;

        /// <summary>Leave an opening in the middle of each lot edge this choice fences.</summary>
        public readonly bool EdgeOpenings;

        /// <summary>Width of that opening, in metres.</summary>
        public readonly float OpeningWidth;

        public FenceChoice(GameObject prefab, Material shade, GameObject endPost,
                           bool stretchToFit = false, bool edgeOpenings = false,
                           float openingWidth = 0f)
        {
            Prefab = prefab;
            Shade = shade;
            EndPost = endPost;
            StretchToFit = stretchToFit;
            EdgeOpenings = edgeOpenings;
            OpeningWidth = openingWidth;
        }

        public bool IsValid => Prefab != null;
    }

    /// <summary>
    ///     Combined above-road content config — prefabs AND placement behaviour together.
    ///     Merges the old streetscape settings (toggles/spacing) and
    ///     catalog (prefab references) into a single ScriptableObject.
    /// </summary>
    [CreateAssetMenu(menuName = "Zombera/World/City Streetscape Config", fileName = "CityStreetscapeConfig")]
    public sealed class CityStreetscapeConfig : ScriptableObject
    {
        // ── Fences ───────────────────────────────────────────────────

        [Header("Fences")]
        [Tooltip("Per-district fence styles. Resolution is per NAMED AREA, not per lot, so a " +
                 "suburb does not alternate styles at every boundary.")]
        public FenceStyleRule[] fenceStyles;

        [Tooltip("Fallback used when no rule matches the area's district. Also the prefab the " +
                 "small-prop cull tool treats as 'the fence'.")]
        public GameObject fencePrefab;

        // ── District Perimeter Fences ────────────────────────────────

        [Header("District Perimeter Fences")]
        [Tooltip("Fence the perimeter of every WHOLE-BLOCK district - Park, Hospital, Military. " +
                 "These are never subdivided into lots, so they get no lot edges for the normal " +
                 "fence pass to walk; their block boundary is the only edge they have. Each one " +
                 "uses whatever its own district rule resolves to.")]
        public bool buildDistrictPerimeterFences = true;

        [Tooltip("Distance a perimeter fence is inset from the block boundary. It keeps the " +
                 "fence clear of the footpath and the corner crossings. For Park it must also " +
                 "stay BELOW the park's own scatter inset " +
                 "(CityParkScatterSettings.loopPathInsetMeters) or trees will grow through the " +
                 "wall. 3 m matches the road setback the residential lot fences already use.")]
        [Min(0f)] public float districtPerimeterInsetMeters = 3f;

        [Tooltip("Width of the pedestrian entrance left in the middle of each long perimeter " +
                 "side, with a column standing on EACH side of it. 0 disables entrances and " +
                 "gives an unbroken perimeter. A side is only given one when it is long enough " +
                 "to keep two modules of fence on both sides of the opening.")]
        [Min(0f)] public float districtEntranceWidthMeters = 3f;

        /// <summary>
        ///     Resolves the fence for one named area: prefab, shade and end post.
        /// </summary>
        /// <remarks>
        ///     Deterministic, not random: both the variant and the shade are hashed from the city
        ///     seed and the area name, so the same world build always produces the same suburb in
        ///     the same colour. A <c>Random.Range</c> here would reshuffle every rebuild, which is
        ///     exactly the kind of silent non-reproducibility this project has been bitten by.
        ///     <para>
        ///         Variant and shade use DIFFERENT hash salts. Sharing one would make shade index
        ///         and variant index co-vary, so a two-variant, six-shade rule could only ever
        ///         reach two of its six colours.
        ///     </para>
        /// </remarks>
        public FenceChoice ResolveFence(CityDistrictType district, int seed, string areaName)
        {
            if (fenceStyles != null)
            {
                for (var i = 0; i < fenceStyles.Length; i++)
                {
                    var rule = fenceStyles[i];
                    if (rule.variants == null || rule.variants.Length == 0) continue;
                    if (!RuleCovers(rule, district)) continue;

                    var v = PickIndex(seed, areaName, i, 101, rule.variants.Length);
                    var variant = rule.variants[v];
                    if (variant.prefab == null) continue;

                    Material shade = null;
                    if (variant.shades != null && variant.shades.Length > 0)
                    {
                        var s = PickIndex(seed, areaName, i, 211, variant.shades.Length);
                        shade = variant.shades[s];
                    }

                    return new FenceChoice(variant.prefab, shade, variant.endPostPrefab,
                                           variant.stretchRunToFit, variant.edgeOpenings,
                                           districtEntranceWidthMeters);
                }
            }

            return new FenceChoice(fencePrefab, null, null);
        }

        private static bool RuleCovers(FenceStyleRule rule, CityDistrictType district)
        {
            if (rule.districts == null) return false;
            for (var i = 0; i < rule.districts.Length; i++)
                if (rule.districts[i] == district) return true;
            return false;
        }

        /// <summary>Deterministic index into a list; <paramref name="salt"/> separates the draws.</summary>
        private static int PickIndex(int seed, string areaName, int ruleIndex, int salt, int count)
        {
            if (count <= 1) return 0;

            unchecked
            {
                var h = seed * 397 ^ (ruleIndex * 31 + salt);
                if (!string.IsNullOrEmpty(areaName))
                    for (var i = 0; i < areaName.Length; i++) h = h * 31 + areaName[i];

                // Positive modulo: int.MinValue has no positive counterpart, and a bare Abs of it
                // stays negative and would index backwards off the array.
                if (h == int.MinValue) return 0;
                return Mathf.Abs(h) % count;
            }
        }

        // ── Buildings ────────────────────────────────────────────────

        [Header("Buildings")]
        [Tooltip("Folder containing assembled building prefabs.")]
        public string assembledPrefabFolder = "Assets/02_Shared/Prefabs/Building/Buildings_Modular_Complete";

        [Tooltip("Folder containing building proxy prefabs.")]
        public string proxyPrefabFolder = "Assets/02_Shared/Proxies/Buildings_Complete";

        // ── Lot Decoration ───────────────────────────────────────────

        [Header("Lot Decoration")]
        [Tooltip("Folder containing tree and bush prefabs (root level only).")]
        public string treePrefabFolder = CityLotDecorationCatalogLoader.DefaultTreeFolder;

        // ── Traffic Lights ───────────────────────────────────────────

        [Header("Traffic Lights")]
        [Tooltip("Prefab for traffic signal poles at junctions.")]
        public GameObject trafficSignalPrefab;
        public bool spawnTrafficLights = true;
        [Min(0f)] public float trafficSignalSetbackMeters = 2.5f;
        [Min(0f)] public float trafficSignalLateralOffsetMeters = 1.8f;
        public bool placeSignalsOnTerminatingBranch = true;

        // ── Street Signs ─────────────────────────────────────────────

        [Header("Street Signs")]
        [Tooltip("Prefab for street name signs at junctions.")]
        public GameObject streetSignPrefab;
        public bool spawnStreetSigns = true;
        [Min(0f)] public float streetSignCornerOffsetMeters = 3.5f;

        // ── Street Lamps ─────────────────────────────────────────────

        [Header("Street Lamps")]
        [Tooltip("Prefab for street lamps placed along road edges.")]
        public GameObject streetLampPrefab;

        // ── Power Lines ──────────────────────────────────────────────

        [Header("Power Lines")]
        [Tooltip("Prefab for utility / power-line poles.")]
        public GameObject utilityPolePrefab;
        [Tooltip("Material for power-line wires.")]
        public Material powerLineWireMaterial;
        public bool spawnPowerLines = true;
        [Min(1f)] public float utilityPoleSpacingMeters = 40f;
        [Tooltip("Distance of the pole line outside each lot's street-facing edge, onto the sidewalk/footpath strip.")]
        [Min(0f)] public float utilityPoleLateralOffsetMeters = 1.5f;
        [Tooltip("Extra clearance around each lot's painted driveway and front-door path so poles stand clear of the crossings.")]
        [Min(0f)] public float utilityPoleCrossingClearanceMeters = 0.75f;
        public bool alternatePowerLineSides = true;
        [Min(0.01f)] public float powerLineWireWidthMeters = 0.05f;

        // ── Parked Cars ──────────────────────────────────────────────

        [Header("Parked Cars")]
        [Tooltip("Prefabs for parked cars (randomly selected).")]
        public GameObject[] parkedCarPrefabs;
        public bool spawnParkedCars = true;
        [Tooltip("Chance (0–1) that a residential house gets a car parked on its driveway.")]
        [Range(0f, 1f)] public float parkedCarLotChance = 0.5f;
        [Tooltip("Chance (0–1) that a commercial car-park stall holds a car. Higher than the " +
                 "driveway chance on purpose: a car park reads as wrong when it is sparse.")]
        [Range(0f, 1f)] public float parkedCarStallChance = 0.55f;
        [Min(1f)] public float parkedCarSpacingMeters = 12f;
        [Min(0f)] public float parkedCarShoulderOffsetMeters = 0.8f;
        [Range(0f, 1f)] public float parkedCarLocalDensity = 0.7f;
        [Range(0f, 1f)] public float parkedCarArterialDensity = 0.35f;
        [Range(0f, 1f)] public float parkedCarHighwayDensity = 0.1f;
        [Min(0f)] public float parkedCarJunctionExclusionMeters = 12f;

        // ── Street Furniture ─────────────────────────────────────────

        [Header("Street Furniture")]
        [Tooltip("Prefab for benches.")]
        public GameObject benchPrefab;
        [Tooltip("Prefab for mailboxes.")]
        public GameObject mailboxPrefab;
        [Tooltip("Prefab for fire hydrants.")]
        public GameObject fireHydrantPrefab;
        [Tooltip("Prefab for trash cans.")]
        public GameObject trashCanPrefab;
        public bool spawnStreetFurniture = true;
        [Min(0f)] public float streetFurnitureMinSeparationMeters = 4f;
        [Range(0f, 1f)] public float benchDensityPer100Meters = 0.15f;
        [Range(0f, 1f)] public float mailboxDensityPer100Meters = 0.08f;
        [Range(0f, 1f)] public float hydrantDensityPer100Meters = 0.05f;
        [Range(0f, 1f)] public float trashCanDensityPer100Meters = 0.1f;
    }
}
