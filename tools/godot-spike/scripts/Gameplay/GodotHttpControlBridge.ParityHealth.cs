// GodotHttpControlBridge.ParityHealth.cs — Partial extension for GET /parity/health
// returning live JSON status across G1-G60 runtime subsystems via GodotPlaytestController.
// Lives in scripts/Gameplay/ to keep strict zero-overlap with scripts/Bridge/ lanes.

namespace Zombera.GodotSpike
{
    public sealed partial class GodotHttpControlBridge
    {
        public string BuildParityHealthResponseJson()
        {
            var ctrl = _host?.Subsystems?.GameplaySystem as GodotPlaytestController;
            return ctrl != null
                ? ctrl.BuildParityHealthJson()
                : "{\"ok\":false,\"error\":\"playtestController unavailable\"}";
        }

        private bool TryHandleParityHealthRoute(PendingRequest req)
        {
            if (req.Method != "GET" || req.Path != "/parity/health")
                return false;

            var ctrl = _host?.Subsystems?.GameplaySystem as GodotPlaytestController;
            if (ctrl == null)
            {
                req.CompleteJson(503, "{\"ok\":false,\"error\":\"playtestController unavailable\"}");
                return true;
            }

            req.CompleteJson(200, ctrl.BuildParityHealthJson());
            return true;
        }
    }
}
