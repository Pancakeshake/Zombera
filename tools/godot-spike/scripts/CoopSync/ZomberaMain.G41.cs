// ZomberaMain.G41.cs — parity hook for the G41 live multi-PC co-op world-state replication lane.
using Godot;
using Zombera.GodotSpike.CoopSync;

namespace Zombera.GodotSpike
{
    public partial class ZomberaMain
    {
        public GodotCoopWorldReplicationService CoopWorldSync { get; private set; }

        partial void InitParityG41() => CoopWorldSync = new GodotCoopWorldReplicationService();

        partial void TickParityG41(float dt) => CoopWorldSync?.InterpolateRemotes(dt > 0f ? dt * 10f : 0f);

        partial void InputParityG41(InputEvent @event, bool isPlaying, ref bool handled) { }

        partial void SmokeParityG41(ref bool allOk)
        {
            var r = GodotCoopWorldReplicationService.RunHeadlessSelfTest();
            if (!r.Ok) allOk = false;
            GD.Print($"[CoopWorldSync] SelfTest={(r.Ok ? "PASS" : "FAIL")} DeltasOk={r.DeltasOk} AntiDupeLootOk={r.AntiDupeLootOk} DropInSnapshotOk={r.DropInSnapshotOk} BytesPerTick={r.BytesPerTick} ZombiesSynced={r.ZombiesSynced}" + (string.IsNullOrEmpty(r.Error) ? "" : $" Error={r.Error}"));
        }

        partial void DisposeParityG41() => CoopWorldSync = null;
    }
}
