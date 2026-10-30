// Scope: player-driven engine sources (ISfxEngineSource) merged into the same nearest-N slots as traffic cars.
// Kept in its own partial so the traffic polling path stays easy to compare against the v3i control.

using UnityEngine;

namespace Zombera.Audio
{
    public sealed partial class SfxVehicleEngineTracker
    {
        /// <summary>Candidate kind for a registered player vehicle; traffic uses 0 (car) and 1 (bike).</summary>
        public const int CandidateSourceKind = 2;

        private readonly ISfxEngineSource[] _sourceSnapshot = new ISfxEngineSource[SfxEngineSources.Capacity];

        /// <summary>
        ///     Appends every live, in-radius source to the car or bike candidate array by <c>IsBike</c>, so it
        ///     competes with traffic for the same nearest-N slots. Sources are snapshotted into their own slot
        ///     table; the candidate payload is the negative <c>-(slot + 1)</c>, so it can never be mistaken for a
        ///     traffic snapshot index.
        /// </summary>
        public static void AppendSourceCandidates(ISfxEngineSource[] sources, int sourceCount,
            Vector3 listenerPosition, float radiusSqr, SfxCandidate[] carCandidates, int carCount,
            SfxCandidate[] bikeCandidates, int bikeCount, out int mergedCarCount, out int mergedBikeCount)
        {
            mergedCarCount = carCount;
            mergedBikeCount = bikeCount;
            if (sources == null) return;

            var limit = Mathf.Min(sourceCount, sources.Length);
            for (var i = 0; i < limit; i++)
            {
                var source = sources[i];
                if (!IsLive(source)) continue;
                AppendSourceCandidate(source.Id, source.Transform.position, i, source.IsBike,
                    listenerPosition, radiusSqr, carCandidates, mergedCarCount, bikeCandidates,
                    mergedBikeCount, out mergedCarCount, out mergedBikeCount);
            }
        }

        /// <summary>
        ///     The allocation-free, scene-free core of the merge: one source position becomes one candidate in the
        ///     car or bike array. Exposed so EditMode tests can prove nearest-slot competition without a
        ///     <see cref="Transform" /> (which cannot be constructed outside the Unity player).
        /// </summary>
        public static void AppendSourceCandidate(int sourceId, Vector3 position, int sourceSlot, bool isBike,
            Vector3 listenerPosition, float radiusSqr, SfxCandidate[] carCandidates, int carCount,
            SfxCandidate[] bikeCandidates, int bikeCount, out int mergedCarCount, out int mergedBikeCount)
        {
            mergedCarCount = carCount;
            mergedBikeCount = bikeCount;
            if ((position - listenerPosition).sqrMagnitude > radiusSqr) return;

            var candidate = default(SfxCandidate);
            candidate.Id = sourceId;
            candidate.Position = position;
            candidate.Payload = -(sourceSlot + 1);
            candidate.Kind = CandidateSourceKind;

            if (isBike)
            {
                if (bikeCandidates == null || mergedBikeCount >= bikeCandidates.Length) return;
                bikeCandidates[mergedBikeCount] = candidate;
                mergedBikeCount++;
                return;
            }

            if (carCandidates == null || mergedCarCount >= carCandidates.Length) return;
            carCandidates[mergedCarCount] = candidate;
            mergedCarCount++;
        }

        /// <summary>Snapshots the registry into the fixed slot table the candidates point at.</summary>
        private int FillSources()
        {
            var count = Mathf.Min(SfxEngineSources.Count, _sourceSnapshot.Length);
            for (var i = 0; i < count; i++) _sourceSnapshot[i] = SfxEngineSources.Get(i);
            for (var i = count; i < _sourceSnapshot.Length; i++) _sourceSnapshot[i] = null;
            return count;
        }

        private ISfxEngineSource SourceFor(SfxCandidate candidate)
        {
            if (candidate.Kind != CandidateSourceKind) return null;
            var slot = -candidate.Payload - 1;
            if (slot < 0 || slot >= _sourceSnapshot.Length) return null;
            var source = _sourceSnapshot[slot];
            return IsLive(source) ? source : null;
        }

        private SfxCueKind CueKindFor(SfxCandidate candidate)
        {
            if (candidate.Kind == CandidateBike) return SfxCueKind.BikeEngineLoop;
            if (candidate.Kind != CandidateSourceKind) return SfxCueKind.CarEngineLoop;
            var source = SourceFor(candidate);
            return source != null && source.IsBike ? SfxCueKind.BikeEngineLoop : SfxCueKind.CarEngineLoop;
        }

        private static bool IsLive(ISfxEngineSource source)
        {
            if (source == null) return false;
            if (source is UnityEngine.Object unityObject && unityObject == null) return false;
            return source.Transform != null;
        }
    }
}
