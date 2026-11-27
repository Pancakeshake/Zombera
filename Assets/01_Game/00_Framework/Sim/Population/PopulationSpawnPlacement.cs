using Zombera.Sim;

namespace Zombera.World.Population
{
    /// <summary>
    ///     Where a materialised population body is allowed to have landed, in XZ only. Unity-free so the
    ///     offline population gate can test the rule without a scene.
    /// </summary>
    public static class PopulationSpawnPlacement
    {
        /// <summary>
        ///     Furthest a placed body may sit from its requested XZ. 16 m covers the 15 m outer tier of the
        ///     default NavMesh sample radii, plus a margin. A world-origin miss is thousands of metres out.
        /// </summary>
        public const float MaxPlacementErrorMeters = 16f;

        /// <summary>
        ///     True when <paramref name="actualX" />/<paramref name="actualZ" /> is at most
        ///     <see cref="MaxPlacementErrorMeters" /> horizontally from the wanted spot, inclusive.
        /// </summary>
        public static bool IsPlacedAt(float wantedX, float wantedZ, float actualX, float actualZ)
        {
            var dx = actualX - wantedX;
            var dz = actualZ - wantedZ;
            if (!SimMath.IsFinite(dx) || !SimMath.IsFinite(dz)) return false;

            return dx * dx + dz * dz <= MaxPlacementErrorMeters * MaxPlacementErrorMeters;
        }
    }
}
