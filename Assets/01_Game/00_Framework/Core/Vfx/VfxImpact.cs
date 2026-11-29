using UnityEngine;

namespace Zombera.Vfx
{
    /// <summary>One impact request. A readonly struct so firing a shot allocates nothing.</summary>
    public readonly struct VfxImpact
    {
        public readonly Vector3 Point;
        public readonly Vector3 Normal;
        public readonly Collider Collider;
        public readonly SurfaceKind Surface;
        public readonly ImpactClass Class;
        public readonly float Strength01;
        public readonly VfxPriority Priority;
        /// <summary>Explosion blast radius in metres; 0 when the impact is not a blast.</summary>
        public readonly float BlastRadius;

        public VfxImpact(
            Vector3 point,
            Vector3 normal,
            Collider collider,
            SurfaceKind surface,
            ImpactClass impactClass,
            float strength01 = 1f,
            VfxPriority priority = VfxPriority.ActiveCombat,
            float blastRadius = 0f)
        {
            Point = point;
            Normal = normal;
            Collider = collider;
            Surface = surface;
            Class = impactClass;
            Strength01 = strength01;
            Priority = priority;
            BlastRadius = blastRadius;
        }
    }
}
