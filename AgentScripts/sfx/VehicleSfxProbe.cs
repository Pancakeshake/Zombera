// Play-mode only: proves the v3j driven-car hook in the live scene. Start() parks a probe object 3 m beside the player,
// registers it through the REAL SfxEngineSources registry (negative id) and fires SfxVehicleOneShots.PlayCrash. Wait at
// least one engine poll (> 0.5 s), then Check() reads SfxPlaybackLog: PASS needs a vehicle.engine entry at the probe and a
// vehicle.crash entry with cue Vehicle.Crash. Check() always unregisters and destroys the probe. ASCII only.
using System.Globalization;
using UnityEngine;
using Zombera.Audio;

public static class VehicleSfxProbe
{
    private const int ProbeId = -4242;
    private const string ProbeName = "~SfxProbeCar";

    private sealed class ProbeSource : ISfxEngineSource
    {
        private readonly Transform _transform;

        public ProbeSource(Transform transform)
        {
            _transform = transform;
        }

        public int Id => ProbeId;
        public Transform Transform => _transform;
        public float SpeedMetersPerSecond => 6f;
        public bool IsBike => false;
    }

    public static string Start()
    {
        if (!Application.isPlaying) return "not in play mode";
        var player = FindPlayer();
        if (player == null) return "no player unit";

        Cleanup();
        var probe = new GameObject(ProbeName);
        probe.transform.position = player.position + player.right * 3f;
        var registered = SfxEngineSources.Register(new ProbeSource(probe.transform));
        SfxVehicleOneShots.PlayCrash(probe.transform.position, 1f);
        return "started registered=" + registered + " sources=" + SfxEngineSources.Count + " probe=" +
               Format(probe.transform.position) + " t=" + Time.time.ToString("0.0", CultureInfo.InvariantCulture);
    }

    public static string Check()
    {
        if (!Application.isPlaying) return "not in play mode";
        var probe = GameObject.Find(ProbeName);
        if (probe == null) return "FAIL no probe object (run Start first)";

        var probePosition = probe.transform.position;
        var buffer = new SfxPlaybackEntry[SfxPlaybackLog.Capacity];
        var count = SfxPlaybackLog.Shared.CopyRecent(buffer);
        var engine = 0;
        var crash = 0;
        for (var i = 0; i < count; i++)
        {
            var entry = buffer[i];
            if ((entry.Position - probePosition).sqrMagnitude > 1f) continue;
            if (entry.SourceTag == "vehicle.engine") engine++;
            if (entry.SourceTag == "vehicle.crash" && entry.CueId == "Vehicle.Crash") crash++;
        }

        Cleanup();
        var pass = engine > 0 && crash > 0;
        return (pass ? "PASS" : "FAIL") + " engineAtProbe=" + engine + " crashAtProbe=" + crash +
               " sourcesAfterCleanup=" + SfxEngineSources.Count;
    }

    private static void Cleanup()
    {
        for (var i = SfxEngineSources.Count - 1; i >= 0; i--)
        {
            var source = SfxEngineSources.Get(i);
            if (source != null && source.Id == ProbeId) SfxEngineSources.Unregister(source);
        }

        var stale = GameObject.Find(ProbeName);
        if (stale != null) Object.Destroy(stale);
    }

    private static Transform FindPlayer()
    {
        var manager = Zombera.Systems.UnitManager.Instance;
        var unit = manager != null ? manager.FindFirstUnitByRole(Zombera.Characters.UnitRole.Player) : null;
        return unit != null ? unit.transform : null;
    }

    private static string Format(Vector3 value)
    {
        return "(" + value.x.ToString("0.0", CultureInfo.InvariantCulture) + "," +
               value.y.ToString("0.0", CultureInfo.InvariantCulture) + "," +
               value.z.ToString("0.0", CultureInfo.InvariantCulture) + ")";
    }
}
