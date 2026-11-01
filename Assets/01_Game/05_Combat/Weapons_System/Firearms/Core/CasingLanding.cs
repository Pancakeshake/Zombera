// The one landing solve a casing gets: the spawn raycast is taken once, candidates are filtered in
// pure code, and a missing/rejected hit falls back to the terrain (or 2 m below the port) so a case
// can never float or sink into terrain. Unity-free so every branch below is an offline test.
using System;

namespace Zombera.Combat.Firearms
{
    /// <summary>One downward-raycast candidate. Distance and point Y are enough: the ray is vertical.</summary>
    public struct CasingProbeHit
    {
        public float Distance;
        public float PointY;
        public float NormalX;
        public float NormalY;
        public float NormalZ;
        public bool Reject;      // unit, vehicle, or a non-kinematic rigidbody
        public bool IsTerrain;   // TerrainCollider: the one surface that is not "hard"
    }

    public struct CasingLandingResult
    {
        public bool HasHit;         // false = terrain / fallback landing, never a raycast surface
        public float X;
        public float Y;
        public float Z;
        public float NormalX;
        public float NormalY;
        public float NormalZ;
        public bool HardSurface;    // true unless the hit is terrain; a landing with no hit is false
        public bool Rejected;       // a hit was found but it was a unit/vehicle/thing that moves
        public bool UsedFallback;   // no usable hit: terrain sample or port - 2 m
        public float FlightSeconds;
    }

    public static class CasingLandingSolver
    {
        public const float Gravity = 9.81f;
        public const float MaxProbeDistance = 8f;
        public const float MinFlightSeconds = 0.55f;
        public const float MaxFlightSeconds = 0.75f;
        public const float MissingGroundDropMeters = 2f;

        /// <summary>
        /// Nearest usable hit wins. A hit above the port is not a floor (an overhang does not collect
        /// brass), and a hit on a unit/vehicle is rejected outright. Only when nothing usable exists
        /// does the terrain height (then port - 2 m) become the landing.
        /// </summary>
        public static CasingLandingResult Resolve(
            float portX,
            float portY,
            float portZ,
            CasingProbeHit[] hits,
            int count,
            bool hasTerrain,
            float terrainHeight)
        {
            var result = new CasingLandingResult
            {
                X = portX,
                Y = portY - MissingGroundDropMeters,
                Z = portZ,
                NormalX = 0f,
                NormalY = 1f,
                NormalZ = 0f
            };

            var best = -1;
            var bestDistance = float.MaxValue;
            for (var i = 0; i < count; i++)
            {
                if (hits[i].Reject || hits[i].PointY > portY + 0.01f || hits[i].Distance > MaxProbeDistance)
                {
                    result.Rejected |= hits[i].Reject;
                    continue;
                }

                if (hits[i].Distance >= bestDistance)
                {
                    continue;
                }

                bestDistance = hits[i].Distance;
                best = i;
            }

            if (best >= 0)
            {
                result.HasHit = true;
                result.Y = hits[best].PointY;
                result.NormalX = hits[best].NormalX;
                result.NormalY = hits[best].NormalY;
                result.NormalZ = hits[best].NormalZ;
                result.HardSurface = !hits[best].IsTerrain;
            }
            else if (hasTerrain)
            {
                result.Y = terrainHeight;
                result.UsedFallback = true;
            }
            else
            {
                result.UsedFallback = true;
            }

            result.FlightSeconds = FlightSeconds(portY, result.Y);
            return result;
        }

        /// <summary>Fixed-arc flight, clamped to the approved 0.55-0.75 s window.</summary>
        public static float FlightSeconds(float portY, float landY)
        {
            var drop = portY - landY;
            if (drop <= 0f)
            {
                return MinFlightSeconds;
            }

            var t = (float)Math.Sqrt(2.0 * drop / Gravity);
            if (t < MinFlightSeconds) return MinFlightSeconds;
            if (t > MaxFlightSeconds) return MaxFlightSeconds;
            return t;
        }

        /// <summary>Position along the arc at normalised time. No physics body, no second probe.</summary>
        public static void SampleArc(
            float startX, float startY, float startZ,
            float landX, float landY, float landZ,
            float t01,
            out float x, out float y, out float z)
        {
            if (t01 < 0f) t01 = 0f;
            if (t01 > 1f) t01 = 1f;
            x = startX + ((landX - startX) * t01);
            z = startZ + ((landZ - startZ) * t01);
            var linear = startY + ((landY - startY) * t01);
            var arc = 4f * t01 * (1f - t01) * (0.18f + (0.10f * (startY - landY)));
            y = linear + arc;
        }
    }
}
