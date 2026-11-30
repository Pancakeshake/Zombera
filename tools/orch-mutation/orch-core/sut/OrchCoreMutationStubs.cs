// OrchCoreMutationStubs.cs — Minimal non-mutated compile stubs so GameSimEndpoints.cs
// links cleanly in isolation without compiling WorldSim / GameSimWorldHost.

namespace ZomberaOrchHub.WorldSim
{
    public sealed class GameSimStepRequest { }
    public sealed class GameSimTuning { }
}

namespace ZomberaOrchHub.Services
{
    public sealed record StaticFileResult(bool Ok, int StatusCode, string? Error, string? Mime, string? FilePath, string? ETag);

    public sealed class WorldScenePacker { }

    public sealed class GameSimService
    {
        public StaticFileResult ResolveAppFile(string? path) => new(false, 404, "stub", null, null, null);
        public StaticFileResult ResolveGameSimAsset(string file) => new(false, 404, "stub", null, null, null);
        public StaticFileResult ResolveVehicleGlb(string file) => new(false, 404, "stub", null, null, null);
        public (int Code, object Body) Step(string seedId, WorldSim.GameSimStepRequest? req) => (404, new { });
        public (int Code, object Body) GetBuildingDetail(string seedId, int idx, float x, float z) => (404, new { });
        public (int Code, object Body) GetTuning(string seedId) => (404, new { });
        public (int Code, object Body) SetTuning(string seedId, WorldSim.GameSimTuning? req) => (404, new { });
        public object GetParityGates() => new { };
        public (int Code, object Body) GetSeedStamp(string seedId) => (404, new { });
        public (int Code, object Body) ReloadSeed(string seedId, WorldScenePacker packer) => (404, new { });
        public (int Code, object Body) RunRoadAudit(string seedId, float? x, float? z, float r) => (404, new { });
        public (int Code, object Body) RunRoadProbe(string seedId, float? x, float? z, float r, int t) => (404, new { });
        public (int Code, byte[]? Bytes, int Tris, int Junc, int Rds) BuildRoadMeshBinary(string seedId, float? x, float? z, float r) => (404, null, 0, 0, 0);
    }
}

namespace ZomberaOrchHub.Web.Endpoints
{
    public static class GameSimPlaytestEndpoints
    {
        public static void Map(WebApplication app) { }
    }
}
