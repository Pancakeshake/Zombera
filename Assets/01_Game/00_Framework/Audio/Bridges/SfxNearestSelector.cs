using UnityEngine;

namespace Zombera.Audio
{
    /// <summary>One spatial candidate, filled into a preallocated array by the trackers.</summary>
    public struct SfxCandidate
    {
        public int Id;
        public Vector3 Position;
        public int Payload;
        public int Kind;

        public SfxCandidate(int id, Vector3 position, int payload, int kind)
        {
            Id = id;
            Position = position;
            Payload = payload;
            Kind = kind;
        }
    }

    /// <summary>
    ///     Nearest-N partial selection. Writes source indices into a caller-owned array; no sort, no
    ///     temporary list and no allocation. Ties break on the smaller instance id so the result is stable.
    /// </summary>
    public static class SfxNearestSelector
    {
        public static int Select(Vector3 origin, SfxCandidate[] candidates, int candidateCount, int maxCount,
            int[] result)
        {
            if (candidates == null || result == null || candidateCount <= 0 || maxCount <= 0) return 0;

            var wanted = Mathf.Min(maxCount, Mathf.Min(candidateCount, result.Length));
            var picked = 0;
            for (var slot = 0; slot < wanted; slot++)
            {
                var best = FindBest(origin, candidates, candidateCount, result, picked);
                if (best < 0) break;
                result[picked++] = best;
            }

            return picked;
        }

        private static int FindBest(Vector3 origin, SfxCandidate[] candidates, int candidateCount, int[] picked,
            int pickedCount)
        {
            var bestIndex = -1;
            var bestDistance = float.MaxValue;
            var bestId = int.MaxValue;
            for (var i = 0; i < candidateCount; i++)
            {
                if (Contains(picked, pickedCount, i)) continue;
                var distance = (candidates[i].Position - origin).sqrMagnitude;
                if (distance > bestDistance) continue;
                if (distance < bestDistance || candidates[i].Id < bestId)
                {
                    bestIndex = i;
                    bestDistance = distance;
                    bestId = candidates[i].Id;
                }
            }

            return bestIndex;
        }

        private static bool Contains(int[] picked, int pickedCount, int index)
        {
            for (var i = 0; i < pickedCount; i++)
                if (picked[i] == index)
                    return true;
            return false;
        }
    }
}
