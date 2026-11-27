using System.Collections.Generic;
using UnityEngine;

namespace Zombera.World.CityPipeline.WorldBuilder
{
    /// <summary>
    /// Optional per-cell recorder for <see cref="HydrologyInlandCarver"/>, so a cell the carve left undug can
    /// be asked WHY using the carver's own arithmetic instead of a reimplementation of it.
    /// <para>
    /// A bed-clearance failure has three causes needing opposite fixes - the carve was forbidden the cell, the
    /// carve never reached it, or its target never went below the water - and a diagnosis reconstructed
    /// outside the carver can only ever guess which primitive was responsible. This runs the real geometry in
    /// record-only mode (no field, plan or mask writes) and logs every primitive's verdict per probed cell.
    /// </para>
    /// <para>
    /// Bounded on purpose: a handful of cells per run, and nothing is allocated or walked unless
    /// <see cref="HydrologyInlandCarver.ApplyWithProbe"/> is called.
    /// </para>
    /// </summary>
    public sealed partial class InlandWaterCarveProbe
    {
        /// <summary>One primitive's verdict for one probed cell.</summary>
        public readonly struct Verdict
        {
            /// <summary>Which primitive judged it: a segment index, or a control disc.</summary>
            public readonly string Primitive;

            /// <summary>Stable id of the feature whose geometry judged it.</summary>
            public readonly ulong FeatureId;

            /// <summary>Which half of the carve was running.</summary>
            public readonly string Phase;

            /// <summary>Distance from the cell centre to the clamped primitive, i.e. <c>ApplyCell</c>'s distance.</summary>
            public readonly float Distance;

            /// <summary>Distance along the primitive; negative or past its length means outside its span.</summary>
            public readonly float Along;

            /// <summary>Set when the primitive's span clip rejected the cell before any dig target was resolved.</summary>
            public readonly bool SpanClipped;

            /// <summary>Set when the cell stood above the carve ceiling, so the dig declined it.</summary>
            public readonly bool AboveCeiling;

            /// <summary>Set when the carve exclusion mask forbids the cell.</summary>
            public readonly bool Excluded;

            /// <summary>Set when the plan already owned the cell as ocean.</summary>
            public readonly bool OceanOwned;

            /// <summary>Set when the cell's target would have gone below the water on this cross-section.</summary>
            public readonly bool Digs;

            /// <summary>Set when the dig would have taken the cell to the interior bed's hard floor.</summary>
            public readonly bool HardFloor;

            /// <summary>The interpolated cross-section the primitive judged with.</summary>
            public readonly float BedRadius;
            public readonly float ShorelineRadius;
            public readonly float BedWorldY;
            public readonly float SurfaceWorldY;

            /// <summary>Set when the primitive's raise would have lifted the cell.</summary>
            public readonly bool Raises;

            /// <summary>Set when the primitive claimed the cell as this feature's rendered water.</summary>
            public readonly bool Claims;

            /// <summary>Distance from the cell to the water's EDGE, which the raise closure is measured against.</summary>
            public readonly float OutsideMeters;

            /// <summary>Why the cell was not acted on: the first guard that returned, empty when it was acted on.</summary>
            public readonly string Veto;

            /// <summary>True when this judgment actually wrote the field.</summary>
            public readonly bool Committed;

            /// <summary>This feature's own wet-bed record for the cell, at the moment of the judgment.</summary>
            public readonly bool BedMaskSet;

            /// <summary>The cross-feature interior-bed record for the cell, at the moment of the judgment.</summary>
            public readonly bool InteriorBedMaskSet;

            public Verdict(
                string primitive,
                ulong featureId,
                string phase,
                float distance,
                float along,
                bool spanClipped,
                bool aboveCeiling,
                bool excluded,
                bool oceanOwned,
                bool digs,
                bool hardFloor,
                float bedRadius,
                float shorelineRadius,
                float bedWorldY,
                float surfaceWorldY,
                bool raises,
                bool claims,
                float outsideMeters,
                string veto,
                bool committed,
                bool bedMaskSet = false,
                bool interiorBedMaskSet = false)
            {
                Primitive = primitive;
                FeatureId = featureId;
                Phase = phase;
                Distance = distance;
                Along = along;
                SpanClipped = spanClipped;
                AboveCeiling = aboveCeiling;
                Excluded = excluded;
                OceanOwned = oceanOwned;
                Digs = digs;
                HardFloor = hardFloor;
                BedRadius = bedRadius;
                ShorelineRadius = shorelineRadius;
                BedWorldY = bedWorldY;
                SurfaceWorldY = surfaceWorldY;
                Raises = raises;
                Claims = claims;
                OutsideMeters = outsideMeters;
                Veto = veto;
                Committed = committed;
                BedMaskSet = bedMaskSet;
                InteriorBedMaskSet = interiorBedMaskSet;
            }

            public string Describe() =>
                $"{Primitive} {Phase} {FeatureId} d={Distance:F1} along={Along:F1} out={OutsideMeters:F1} " +
                $"{(SpanClipped ? "SPANCLIP " : string.Empty)}" +
                $"{(AboveCeiling ? "ABOVECEIL " : string.Empty)}" +
                $"{(Excluded ? "EXCLUDED " : string.Empty)}" +
                $"{(OceanOwned ? "OCEAN " : string.Empty)}" +
                $"digs={(Digs ? "Y" : "N")} hard={(HardFloor ? "Y" : "N")} " +
                $"raises={(Raises ? "Y" : "N")} claims={(Claims ? "Y" : "N")} " +
                $"{(Committed ? "WROTE" : "no-write")} " +
                $"bedMask={(BedMaskSet ? "Y" : "N")} intMask={(InteriorBedMaskSet ? "Y" : "N")}" +
                $"{(string.IsNullOrEmpty(Veto) ? string.Empty : " veto=" + Veto)} " +
                $"bedR={BedRadius:F1} shoreR={ShorelineRadius:F1} " +
                $"bedY={BedWorldY:F2} surfY={SurfaceWorldY:F2}";
        }

        private readonly Dictionary<int, List<Verdict>> _byCell = new();
        private readonly Dictionary<int, string> _labels = new();
        private readonly LandformField _field;

        public InlandWaterCarveProbe(LandformField field) => _field = field;

        /// <summary>Registers a world cell to record; the label is what the log prints for it.</summary>
        public void Probe(int x, int z, string label)
        {
            if (_field == null || x < 0 || z < 0 || x >= _field.Width || z >= _field.Height)
                return;

            var index = _field.Index(x, z);
            if (_byCell.ContainsKey(index))
                return;

            _byCell[index] = new List<Verdict>(8);
            _labels[index] = $"{label}({x},{z})";
        }

        /// <summary>True when this cell is being recorded, so the callers can skip the work otherwise.</summary>
        public bool IsProbing(int cellIndex) => _byCell.ContainsKey(cellIndex);

        public void Record(int cellIndex, in Verdict verdict)
        {
            if (_byCell.TryGetValue(cellIndex, out var list))
                list.Add(verdict);
        }

        /// <summary>
        /// One block per probed cell: its current height, then every primitive that judged it in carve order -
        /// so the feature and phase behind a lift are attributable rather than inferred.
        /// </summary>
        public string Describe()
        {
            if (_field == null || _byCell.Count == 0)
                return "probe: no cells";

            var text = $"probe cells={_byCell.Count}";
            foreach (var pair in _byCell)
            {
                var index = pair.Key;
                text += $"\n  {_labels[index]} y={_field.WorldHeights[index]:F2} judgments={pair.Value.Count}";
                for (var i = 0; i < pair.Value.Count; i++)
                    text += "\n    " + pair.Value[i].Describe();
            }

            return text;
        }
    }
}
