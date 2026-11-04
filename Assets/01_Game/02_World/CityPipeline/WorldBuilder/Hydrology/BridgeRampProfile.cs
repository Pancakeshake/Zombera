using System;
using UnityEngine;
using Zombera.World.Roads;

namespace Zombera.World.CityPipeline.WorldBuilder
{
    /// <summary>
    ///     The once-computed shape of one bridge-approach ramp: station along the approach from the bridge
    ///     joint, the PRE-STAMP ground there, and the rule's target height.
    /// </summary>
    /// <remarks>
    ///     <para>
    ///     WHY IT IS STORED ON THE CROSSING. DECK v3.3 raised the ground with a 12 m radial stamp and kept a
    ///     static set of the crossings it had marked. A hub stage replay (or a domain reload) emptied that set,
    ///     and a stage-28 replay then re-blended the already-raised terrain and compounded. The profile is built
    ///     once, from ground no stage has stamped yet, and carried on the <see cref="WaterCrossing" /> artifact, so
    ///     the stage-27 stamper and the stage-28 asphalt sampler read the SAME numbers and neither reads back
    ///     terrain it changed.
    ///     </para>
    ///     <para>
    ///     THE TARGET IS A STRAIGHT GRADE FROM THE DECK TO THE PRE-STAMP GROUND AT THE OUTER END. The v3.3 blend
    ///     re-read natural ground at every station, which inherited the 16 m landform raster's staircase (a measured
    ///     seed-1 end stepped 7.6 m across one raster edge, 472% local grade). The table below moves the whole rise
    ///     over the ramp instead, so the carve is the rule's grade and the along-track target error is zero. Where
    ///     the outer ground differs from the joint the fit sampled, the resulting grade is reported against 12.5%
    ///     rather than hidden. The carriageway is flat across its width at the station's target, and the side slope
    ///     is a separate, slope-limited run out to the natural ground.
    ///     </para>
    /// </remarks>
    public sealed class BridgeRampProfile
    {
        /// <summary>Station spacing of the stored table. 1 m is finer than any heightmap cell.</summary>
        public const float StationStepMeters = 1f;

        /// <summary>
        ///     The joint is a cell too. A heightmap cell centre can sit ~1 m on the bridge side of station 0, and a
        ///     strict station &gt;= 0 test leaves the carriageway's last row at natural ground - measured as an
        ///     11.6 m gap under the first asphalt vertex. Cells within this margin are clamped to station 0 (the
        ///     deck end); the asphalt sampler uses the same margin.
        /// </summary>
        public const float JointMarginMeters = 2f;

        private readonly float[] _stations;
        private readonly float[] _natural;
        private readonly float[] _target;

        public readonly Vector2 ApproachXZ;

        /// <summary>Unit direction up the approach, away from the bridge.</summary>
        public readonly Vector2 OutwardXZ;

        public readonly float RampMeters;
        public readonly float DeckWorldY;
        public readonly float OuterNaturalWorldY;
        public readonly float RoadWidthMeters;

        /// <summary>The rule's grade, exactly as <c>BridgeRampFit.Grade</c> reports it.</summary>
        public readonly float RuleGrade;

        /// <summary>The largest |Δtarget/Δstation| in the stored table.</summary>
        public readonly float MaxGrade;

        /// <summary>The largest |target - natural| anywhere on the ramp.</summary>
        public readonly float MaxAbsRise;

        /// <summary>True when the rule could not fit the rise in the available run.</summary>
        public readonly bool Infeasible;

        /// <summary>True when this end may be stamped and sampled (feasible, long enough, no tunnel bore).</summary>
        public readonly bool Walked;

        /// <summary>The run the rule had at this end, from the fit. 0 when the caller did not supply one.</summary>
        public float AvailableMeters;

        /// <summary>The run a cap-grade ramp to this end's ground would need, from the fit.</summary>
        public float RequiredMeters;

        /// <summary>Worst side slope the stamper actually wrote where a claim capped the run, in degrees.</summary>
        public float StampedWorstCapSlopeDeg;

        /// <summary>What capped the worst side run (road/pad/portal/bore/water), or null.</summary>
        public string StampedWorstCap;

        /// <summary>Lateral distance of that worst cap from the centreline, in metres.</summary>
        public float StampedWorstCapLateral;

        /// <summary>Cells this end wrote in this build.</summary>
        public int StampedCells;

        private BridgeRampProfile(
            Vector2 approachXZ, Vector2 outwardXZ, float rampMeters, float deckWorldY,
            float roadWidthMeters, float ruleGrade, float maxGrade, float maxAbsRise,
            bool infeasible, bool walked, float[] stations, float[] natural, float[] target)
        {
            ApproachXZ = approachXZ;
            OutwardXZ = outwardXZ;
            RampMeters = rampMeters;
            DeckWorldY = deckWorldY;
            OuterNaturalWorldY = natural != null && natural.Length > 0 ? natural[natural.Length - 1] : deckWorldY;
            RoadWidthMeters = roadWidthMeters;
            RuleGrade = ruleGrade;
            MaxGrade = maxGrade;
            MaxAbsRise = maxAbsRise;
            Infeasible = infeasible;
            Walked = walked;
            _stations = stations;
            _natural = natural;
            _target = target;
        }

        /// <summary>
        ///     Samples the pre-stamp ground along the approach centreline once and stores the rule's target per
        ///     station. <paramref name="naturalAtStation" /> maps station metres to ground and returns NaN where it
        ///     cannot be sampled. It is the SAME sampler <see cref="BridgeRampRule" /> solved the length with, so
        ///     the grade reported and the grade written are one number.
        /// </summary>
        public static BridgeRampProfile Build(
            Vector2 approachXZ,
            Vector2 outwardXZ,
            float rampMeters,
            float deckWorldY,
            float roadWidthMeters,
            bool infeasible,
            bool blocked,
            Func<float, float> naturalAtStation)
        {
            var length = Mathf.Max(0f, rampMeters);
            var outward = outwardXZ.sqrMagnitude > 0.0001f ? outwardXZ.normalized : Vector2.up;
            var count = Mathf.Max(2, Mathf.CeilToInt(length / StationStepMeters) + 1);
            var stations = new float[count];
            var natural = new float[count];
            var target = new float[count];
            var last = 0f;
            var haveLast = false;

            for (var i = 0; i < count; i++)
            {
                var station = i == count - 1 ? length : Mathf.Min(i * StationStepMeters, length);
                stations[i] = station;
                var value = naturalAtStation != null ? naturalAtStation(station) : float.NaN;
                if (float.IsNaN(value) || float.IsInfinity(value))
                    value = haveLast ? last : deckWorldY;
                natural[i] = value;
                last = value;
                haveLast = true;
            }

            // A STRAIGHT GRADE FROM THE DECK TO THE PRE-STAMP GROUND AT THE OUTER END. The rule chose this length
            // because this end's ground is within the cap, so this table is the rule. The v3.4 table moved the
            // whole joint-to-outer rise over a length solved from the joint; v3.5 solves the length from the outer
            // ground itself, which is why a feasible end cannot read 66% while the fit says 12%.
            var endGround = natural[count - 1];
            for (var i = 0; i < count; i++)
            {
                var t = length > 0.0001f ? Mathf.Clamp01(stations[i] / length) : 1f;
                target[i] = Mathf.Lerp(deckWorldY, endGround, t);
            }

            // The grade the table writes: the whole rise over the whole ramp. RuleGrade and MaxGrade are the same
            // number by construction; both are kept because two consumers/log lines name them differently.
            var ruleGrade = length > 0.0001f ? Mathf.Abs(endGround - deckWorldY) / length : 0f;
            var maxGrade = ruleGrade;
            var maxRise = 0f;
            for (var i = 0; i < count; i++)
                maxRise = Mathf.Max(maxRise, Mathf.Abs(target[i] - natural[i]));

            // An infeasible end IS built: it keeps HEAD's length and grade (the defined path), so the stamper and
            // the asphalt still agree and the player gets a connected ramp. "Walked" therefore means "stamped and
            // sampled", not "at or under the cap"; Infeasible is the separate flag the report counts.
            var walked = !blocked && length > BridgeRampRule.MinimumRampMeters;
            return new BridgeRampProfile(
                approachXZ, outward, length, deckWorldY, Mathf.Max(0.5f, roadWidthMeters), ruleGrade,
                maxGrade, maxRise, infeasible, walked, stations, natural, target);
        }

        /// <summary>Half width of the flat carriageway + verge that carries the asphalt.</summary>
        public float CrestHalfWidth(float terrainShoulderMeters) =>
            Mathf.Max(1f, RoadWidthMeters * 0.5f) + Mathf.Max(0f, terrainShoulderMeters);

        /// <summary>Projects a world point onto this ramp's centreline.</summary>
        public void Project(Vector2 worldXZ, out float stationMeters, out float lateralSigned)
        {
            var dx = worldXZ.x - ApproachXZ.x;
            var dz = worldXZ.y - ApproachXZ.y;
            stationMeters = dx * OutwardXZ.x + dz * OutwardXZ.y;
            // Positive on the left of the approach direction; the caller maps the sign to a side cap.
            lateralSigned = -dx * OutwardXZ.y + dz * OutwardXZ.x;
        }

        /// <summary>Height the carriageway must hold at a station, or NaN outside the ramp.</summary>
        public float TargetAt(float stationMeters)
        {
            if (stationMeters < 0f || stationMeters > RampMeters)
                return float.NaN;
            return Interpolate(_target, stationMeters);
        }

        /// <summary>Pre-stamp ground on the centreline at a station, or NaN outside the ramp.</summary>
        public float NaturalAt(float stationMeters)
        {
            if (stationMeters < 0f || stationMeters > RampMeters)
                return float.NaN;
            return Interpolate(_natural, stationMeters);
        }

        /// <summary>The rule's weight at a station: 1 at the joint, 0 at the outer end.</summary>
        public float WeightAt(float stationMeters) =>
            RampMeters > 0.0001f ? Mathf.Clamp01(1f - stationMeters / RampMeters) : 0f;

        /// <summary>Number of stored stations, for a replay that has to carry the table across a process.</summary>
        public int StationCount => _stations.Length;

        public float StationAt(int index) => _stations[index];

        public float NaturalSampleAt(int index) => _natural[index];

        public float TargetSampleAt(int index) => _target[index];

        /// <summary>
        ///     Rebuilds a profile from a persisted table (the stage-28 replay proof). The caller has already
        ///     restored the approach direction, deck end and geometry; this carries the pre-stamp samples and the
        ///     targets exactly, so the replay does not have to read terrain it changed.
        /// </summary>
        public static BridgeRampProfile Restore(
            Vector2 approachXZ,
            Vector2 outwardXZ,
            float rampMeters,
            float deckWorldY,
            float roadWidthMeters,
            float ruleGrade,
            float maxGrade,
            float maxAbsRise,
            bool infeasible,
            bool walked,
            float[] stations,
            float[] natural,
            float[] target)
        {
            return new BridgeRampProfile(
                approachXZ, outwardXZ, rampMeters, deckWorldY, roadWidthMeters, ruleGrade,
                maxGrade, maxAbsRise, infeasible, walked, stations, natural, target);
        }

        private float Interpolate(float[] values, float stationMeters)
        {
            var position = stationMeters / StationStepMeters;
            var index = Mathf.Clamp(Mathf.FloorToInt(position), 0, values.Length - 1);
            var next = Mathf.Min(index + 1, values.Length - 1);
            if (next == index)
                return values[index];
            var t = Mathf.Clamp01(position - index);
            return Mathf.Lerp(values[index], values[next], t);
        }
    }
}
