namespace Zombera.World.Traffic
{
    /// <summary>
    ///     The prefab-index and body-tint decisions shared by the runtime pool and the edit-mode tests.
    ///     Kept pure so the "police car is never ambient" rule can be asserted without a scene.
    /// </summary>
    /// <remarks>
    ///     The ambient prefabs occupy indices <c>[0, ambientPrefabCount)</c> and the police prefab is appended
    ///     at <c>ambientPrefabCount</c>. The pure <see cref="TrafficSimulation" /> is handed
    ///     <c>ambientPrefabCount</c> as its <c>PrefabCount</c>, so its <c>_rng.Next(PrefabCount)</c> can never
    ///     return the police index - the exclusion is the index range itself, not a filter applied afterwards.
    /// </remarks>
    public static class TrafficPrefabPolicy
    {
        /// <summary>
        ///     Maps an ambient spawn's requested index into the parked-car range. The simulation already draws
        ///     from that range, so this is the binding half's safety net; it can never return the police index.
        ///     Returns -1 when there is no ambient prefab at all.
        /// </summary>
        public static int ResolveAmbientPrefabIndex(int requestedIndex, int ambientPrefabCount)
        {
            if (ambientPrefabCount <= 0) return -1;
            if (requestedIndex < 0) return 0;
            return requestedIndex < ambientPrefabCount ? requestedIndex : ambientPrefabCount - 1;
        }

        /// <summary>
        ///     Directed Police uses the catalog prefab when one exists and the Sedan stand-in otherwise.
        ///     ArmedResponse deliberately keeps the Sedan so today's look is unchanged.
        /// </summary>
        public static int ResolveDirectedPrefabIndex(VehicleKind kind, int policePrefabIndex, int sedanStandInIndex)
        {
            if (kind == VehicleKind.Police && policePrefabIndex >= 0) return policePrefabIndex;
            return sedanStandInIndex;
        }

        /// <summary>
        ///     A tinted body is a stand-in, never the police model: with a real police prefab the directed
        ///     Police car is untinted, while the fallback Sedan and ArmedResponse keep their tint.
        /// </summary>
        public static bool ShouldTintDirectedBody(VehicleKind kind, int policePrefabIndex)
        {
            if (kind == VehicleKind.Civilian) return false;
            if (kind == VehicleKind.ArmedResponse) return true;
            return policePrefabIndex < 0;
        }

        /// <summary>
        ///     The pool's variant dimension is the vehicle kind, so a tinted directed body (Police fallback /
        ///     ArmedResponse) can never be handed back out as an untinted ambient car.
        /// </summary>
        public static int PoolVariant(VehicleKind kind) => (int)kind;
    }
}
