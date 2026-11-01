// Pure portal-occlusion math for the agent visibility gate: a world-space opening (a window or a doorway) and
// the pyramid from a single eye through its four corners. No registry, no transforms, no allocation: the only
// state is value-type vectors, so the offline host can exercise it exactly as the game does.
//
// A quad's Normal points toward the house interior (the side the eye must be on). A point is inside a pyramid
// when it is beyond the portal plane (the far side from the eye) and inside all four eye->edge side planes.
// A 2D XZ wedge test runs first, so a point outside the opening's horizontal span never touches the planes.

using UnityEngine;

namespace Zombera.Interiors
{
    /// <summary>One opening as a world quad; corners are bottom-a, bottom-b, top-b, top-a in cyclic order.</summary>
    public readonly struct PortalQuad
    {
        public readonly Vector3 A;
        public readonly Vector3 B;
        public readonly Vector3 C;
        public readonly Vector3 D;

        /// <summary>Unit normal facing the house interior (toward the eye that may look through it).</summary>
        public readonly Vector3 Normal;

        public readonly Vector3 Centre;

        public PortalQuad(Vector3 a, Vector3 b, Vector3 c, Vector3 d, Vector3 normal)
        {
            A = a;
            B = b;
            C = c;
            D = d;
            Normal = normal;
            Centre = new Vector3(
                (a.x + b.x + c.x + d.x) * 0.25f,
                (a.y + b.y + c.y + d.y) * 0.25f,
                (a.z + b.z + c.z + d.z) * 0.25f);
        }

        /// <summary>False for a default quad, i.e. a door whose world pose the instance could not resolve.</summary>
        public bool IsValid => Normal.x != 0f || Normal.y != 0f || Normal.z != 0f;

        /// <summary>
        /// The same opening with the normal reversed. An interior doorway is two-sided and the eye may stand in
        /// either room, so the doorway pyramid is built from the normal that faces the eye.
        /// </summary>
        public PortalQuad FlippedNormal() =>
            new(A, B, C, D, new Vector3(-Normal.x, -Normal.y, -Normal.z));

        /// <summary>
        ///     Where a ray crosses this opening's plane, but only when that crossing is strictly inside the
        ///     rectangle. A ray parallel to the wall plane never crosses it, and one that meets the sill, the
        ///     head or either end inset lands exactly on the boundary, so both are rejected. The test is the
        ///     shot gate's half of "pass only a real aperture"; sight has its own containment test.
        /// </summary>
        /// <returns>False for a parallel ray, a crossing behind the origin, a degenerate quad, or a boundary hit.</returns>
        public bool TryRayIntersect(Vector3 origin, Vector3 direction, out float distance)
        {
            distance = 0f;

            var denominator = Dot(Normal, direction);
            if (denominator > -RayParallelEpsilon && denominator < RayParallelEpsilon) return false;

            var t = Dot(Normal, A - origin) / denominator;
            if (t <= 0f) return false;

            var along = B - A;
            var up = D - A;
            var alongLengthSquared = Dot(along, along);
            var upLengthSquared = Dot(up, up);
            if (alongLengthSquared <= QuadMinLengthSquared || upLengthSquared <= QuadMinLengthSquared) return false;

            var point = origin + (direction * t);
            var local = point - A;
            var u = Dot(local, along) / alongLengthSquared;
            var v = Dot(local, up) / upLengthSquared;
            if (u <= InteriorEpsilon || u >= 1f - InteriorEpsilon) return false;
            if (v <= InteriorEpsilon || v >= 1f - InteriorEpsilon) return false;

            distance = t;
            return true;
        }

        private const float RayParallelEpsilon = 1e-6f;
        private const float InteriorEpsilon = 1e-5f;
        private const float QuadMinLengthSquared = 1e-10f;

        private static float Dot(Vector3 a, Vector3 b) => a.x * b.x + a.y * b.y + a.z * b.z;
    }

    /// <summary>An eye-to-quad pyramid: four side planes plus the portal plane, in world space.</summary>
    public struct PortalPyramid
    {
        private const float PlaneTolerance = 1e-4f;
        private const float MinLengthSquared = 1e-10f;
        private const float WedgeTolerance = 1e-8f;

        private PortalQuad _quad;
        private Vector3 _eye;
        private Vector3 _planePoint;
        private Vector3 _planeNormal;
        private SidePlane _side0;
        private SidePlane _side1;
        private SidePlane _side2;
        private SidePlane _side3;

        /// <summary>
        /// Builds the pyramid for one quad; false when the eye is on (or behind) the quad's outward face, which is
        /// the "portal faces away from the eye" rejection, or when an eye->edge plane is degenerate.
        /// </summary>
        public static bool TryBuild(in PortalQuad quad, Vector3 eye, out PortalPyramid pyramid)
        {
            pyramid = default;
            if (!quad.IsValid) return false;
            if (Dot(quad.Normal, eye - quad.A) <= 0f) return false;
            if (!SidePlane.TryBuild(quad.A, quad.B, eye, quad.Centre, out pyramid._side0)) return false;
            if (!SidePlane.TryBuild(quad.B, quad.C, eye, quad.Centre, out pyramid._side1)) return false;
            if (!SidePlane.TryBuild(quad.C, quad.D, eye, quad.Centre, out pyramid._side2)) return false;
            if (!SidePlane.TryBuild(quad.D, quad.A, eye, quad.Centre, out pyramid._side3)) return false;

            pyramid._quad = quad;
            pyramid._eye = eye;
            pyramid._planePoint = quad.A;
            pyramid._planeNormal = quad.Normal;
            return true;
        }

        /// <summary>True when <paramref name="point"/> is inside the pyramid through this opening.</summary>
        public bool Contains(Vector3 point)
        {
            if (!InWedge(_quad, _eye, point)) return false;

            // Beyond the portal plane, on the far side from the eye: the normal faces the eye, so the dot is negative.
            if (Dot(_planeNormal, point - _planePoint) >= 0f) return false;

            return _side0.Contains(point) && _side1.Contains(point) &&
                   _side2.Contains(point) && _side3.Contains(point);
        }

        /// <summary>Cheap 2D early-out: the point's XZ direction from the eye must lie between the bottom corners.</summary>
        public static bool InWedge(in PortalQuad quad, Vector3 eye, Vector3 point)
        {
            var ax = quad.A.x - eye.x;
            var az = quad.A.z - eye.z;
            var bx = quad.B.x - eye.x;
            var bz = quad.B.z - eye.z;
            var px = point.x - eye.x;
            var pz = point.z - eye.z;

            var orient = ax * bz - az * bx;
            if (orient > -WedgeTolerance && orient < WedgeTolerance) return false;

            var first = ax * pz - az * px;
            var second = px * bz - pz * bx;
            return first * orient >= 0f && second * orient >= 0f;
        }

        private readonly struct SidePlane
        {
            private readonly Vector3 _point;
            private readonly Vector3 _normal;

            private SidePlane(Vector3 point, Vector3 normal)
            {
                _point = point;
                _normal = normal;
            }

            public bool Contains(Vector3 point) => Dot(_normal, point - _point) >= -PlaneTolerance;

            public static bool TryBuild(Vector3 a, Vector3 b, Vector3 eye, Vector3 centre, out SidePlane plane)
            {
                plane = default;
                var normal = Cross(b - a, eye - a);
                var lengthSquared = Dot(normal, normal);
                if (lengthSquared <= MinLengthSquared) return false;

                var inverse = 1f / Mathf.Sqrt(lengthSquared);
                normal = new Vector3(normal.x * inverse, normal.y * inverse, normal.z * inverse);
                if (Dot(normal, centre - a) < 0f) normal = new Vector3(-normal.x, -normal.y, -normal.z);
                plane = new SidePlane(a, normal);
                return true;
            }
        }

        private static float Dot(Vector3 a, Vector3 b) => a.x * b.x + a.y * b.y + a.z * b.z;

        private static Vector3 Cross(Vector3 a, Vector3 b) =>
            new(a.y * b.z - a.z * b.y, a.z * b.x - a.x * b.z, a.x * b.y - a.y * b.x);
    }
}
