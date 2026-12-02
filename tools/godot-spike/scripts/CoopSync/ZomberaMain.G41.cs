// ZomberaMain.G41.cs — parity hook for the G41/L19 live multi-PC co-op world-state replication lane
// with zero-GC remote vehicle/ally interpolation, co-op ally ground rings/nameplates, anti-dupe loot lock FX,
// live ENet binary world delta attachment, and deterministic [CoopEndurance] headless self-test proof.

using Godot;
using Zombera.GodotSpike.CoopSync;

namespace Zombera.GodotSpike
{
    public partial class ZomberaMain
    {
        public GodotCoopWorldReplicationService CoopWorldSync { get; private set; }
        private GodotCoopVisualsAndLockFeedback _coopSyncVisuals;

        partial void InitParityG41()
        {
            CoopWorldSync = new GodotCoopWorldReplicationService();
            _coopSyncVisuals = new GodotCoopVisualsAndLockFeedback();
            _coopSyncVisuals.Initialize(this, CoopWorldSync);
            if (CoopSession != null)
            {
                CoopSession.AttachWorldSync(CoopWorldSync);
                CoopSession.PeerLeft += OnCoopPeerLeft;
            }
        }

        partial void TickParityG41(float dt)
        {
            if (CoopWorldSync == null) return;
            CoopWorldSync.TickLeases(dt);
            CoopWorldSync.InterpolateRemotes(dt > 0f ? dt * 10f : 0f);
            _coopSyncVisuals?.Tick(dt);
        }

        partial void InputParityG41(InputEvent @event, bool isPlaying, ref bool handled) { }

        partial void SmokeParityG41(ref bool allOk)
        {
            var r = GodotCoopWorldReplicationService.RunHeadlessSelfTest();
            if (!r.Ok) allOk = false;
            GD.Print($"[CoopWorldSync] SelfTest={(r.Ok ? "PASS" : "FAIL")} DeltasOk={r.DeltasOk} AntiDupeLootOk={r.AntiDupeLootOk} DropInSnapshotOk={r.DropInSnapshotOk} BytesPerTick={r.BytesPerTick} ZombiesSynced={r.ZombiesSynced}" + (string.IsNullOrEmpty(r.Error) ? "" : $" Error={r.Error}"));

            var endurance = CoopSession.RunEnduranceSelfTest(LastFrame, WorldSaveArchive);
            if (!endurance.Ok) allOk = false;
            GD.Print(endurance.FormatSmokeLine());
        }

        partial void DisposeParityG41()
        {
            if (CoopSession != null)
            {
                CoopSession.PeerLeft -= OnCoopPeerLeft;
                CoopSession.AttachWorldSync(null);
            }
            _coopSyncVisuals?.Dispose();
            _coopSyncVisuals = null;
            CoopWorldSync = null;
        }

        private void OnCoopPeerLeft(int peerId) => CoopWorldSync?.RemovePeer(peerId);
    }
}
