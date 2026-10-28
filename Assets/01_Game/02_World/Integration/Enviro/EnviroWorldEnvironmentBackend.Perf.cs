// EnviroWorldEnvironmentBackend.Perf.cs
// Profiler markers for the runtime fog tick. ProfilerMarker.Auto() returns a struct scope,
// so these add attribution without allocating.

using Unity.Profiling;

namespace Zombera.World.Enviro
{
    public sealed partial class EnviroWorldEnvironmentBackend
    {
        private static readonly ProfilerMarker ManagerLookupMarker =
            new("Zombera.Enviro.ManagerLookup");
        private static readonly ProfilerMarker FogTickMarker =
            new("Zombera.Enviro.TickRuntimeFog");
        private static readonly ProfilerMarker EnsureRuntimeFogObjectsMarker =
            new("Zombera.Enviro.EnsureRuntimeFogObjects");
        private static readonly ProfilerMarker ApplyNightFloorMarker =
            new("Zombera.Enviro.ApplyNightFloor");
        private static readonly ProfilerMarker ApplyDensitiesMarker =
            new("Zombera.Enviro.ApplyDensities");
        private static readonly ProfilerMarker InteriorFillApplyMarker =
            new("Zombera.Enviro.InteriorFillApply");
    }
}
