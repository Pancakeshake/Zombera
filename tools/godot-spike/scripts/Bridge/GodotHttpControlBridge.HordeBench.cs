// GodotHttpControlBridge.HordeBench.cs — G10 HTTP benchmark endpoint (POST /horde/stress-bench)
// running the zero-GC .NET 10 SIMD horde steering benchmark at 1k, 2.5k, and 5k live zombies.

using System;
using System.Text.Json;
using Zombera.GodotSpike.Crowd;

namespace Zombera.GodotSpike
{
    public sealed partial class GodotHttpControlBridge
    {
        private bool TryHandleHordeBenchRoute(PendingRequest req)
        {
            if (req.Method != "POST" || req.Path != "/horde/stress-bench")
                return false;

            var ticks = 60;
            var parallel = false;
            if (!string.IsNullOrWhiteSpace(req.Body))
            {
                using var doc = JsonDocument.Parse(req.Body);
                var root = doc.RootElement;
                ticks = ReadInt(root, "ticks", 60);
                parallel = ReadBool(root, "parallel", false);
            }

            var report = GodotHordeStressBenchmark.Run(_host.WorldScene, _host.CityCenter, ticks, parallel);
            req.CompleteJson(200, JsonSerializer.Serialize(report, CoopJsonOpts));
            return true;
        }
    }
}
