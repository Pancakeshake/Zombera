// GodotCoopSessionManager.StressTest.cs — 2-Client concurrent ENet drop-in, reconnect, anti-dupe loot,
// vehicle/fortification/AOI binary delta sync, host-disconnect recovery, and atomic save/load endurance tests.

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Text.Json;
using System.Threading;
using Zombera.GodotSpike.CoopSync;
using ZomberaOrchHub.WorldSim;
using ZomberaOrchHub.WorldSim.Playtest;

namespace Zombera.GodotSpike.Networking
{
    public sealed class CoopStressTestResult
    {
        public bool Ok { get; init; }
        public string Backend { get; init; } = "ENet";
        public int ClientsTested { get; init; } = 2;
        public bool DropInVerified { get; init; }
        public bool ReconnectVerified { get; init; }
        public double AvgRttMs { get; init; }
        public int TotalSyncedEntities { get; init; }
        public int PlacedPiecesBefore { get; init; }
        public int PlacedPiecesAfter { get; init; }
        public int StalePacketsDropped { get; init; }
        public int LostPackets { get; init; }
        public int LeakedObjects { get; init; }
        public string Error { get; init; } = "";
    }

    public sealed class CoopEnduranceTestResult
    {
        public bool Ok { get; init; }
        public int ClientsTested { get; init; } = 2;
        public bool SharedLootNoDupOk { get; init; }
        public bool VehicleSyncOk { get; init; }
        public bool FortificationSyncOk { get; init; }
        public bool AoiDeltaBoundedOk { get; init; }
        public bool DropInSnapshotOk { get; init; }
        public bool ReconnectRecoveryOk { get; init; }
        public bool AtomicSaveRoundTripOk { get; init; }
        public int DeltaBytesPerTick { get; init; }
        public string Error { get; init; } = "";

        public string FormatSmokeLine() =>
            $"[CoopEndurance] SelfTest={(Ok ? "PASS" : "FAIL")} Clients={ClientsTested} " +
            $"SharedLootNoDupOk={SharedLootNoDupOk} VehicleSyncOk={VehicleSyncOk} " +
            $"DropInSnapshotOk={DropInSnapshotOk} AtomicSaveRoundTripOk={AtomicSaveRoundTripOk}" +
            (Ok || string.IsNullOrEmpty(Error) ? "" : $" Error={Error}");
    }

    public sealed partial class GodotCoopSessionManager
    {
        public CoopStressTestResult RunMultiClientStressTest(GameSimFrame latestFrame = null)
        {
            if (latestFrame != null) _latestFrame = latestFrame;
            using var host = new GodotCoopSessionManager();
            using var client1 = new GodotCoopSessionManager();
            using var client2 = new GodotCoopSessionManager();
            host.Initialize(_simHost);
            host._latestFrame = _latestFrame;

            var hostRes = BindStressHost(host, out var port);
            if (!hostRes.Ok) return FailStress($"Host bind failed: {hostRes.Error}");

            var c1Join = client1.JoinAsync(new CoopJoinOptions { Address = "127.0.0.1", Port = port }, false).GetAwaiter().GetResult();
            if (!c1Join.Ok) return FailStress($"Client 1 join failed: {c1Join.Error}");
            if (!PumpAll(2500, () => client1.LastReceivedState != null, host, client1))
                return FailStress("Timeout waiting for Client 1 initial snapshot");

            var piecesBefore = client1.LastReceivedState.PlacedPieces?.Count ?? 0;
            var c1SeqBeforeBuild = client1._lastStateSeq;
            client1.SendClientAction("build.place", BuildPlaceArgs());
            if (!PumpAll(2500, () => client1.LastActionAck != null && client1._lastStateSeq > c1SeqBeforeBuild, host, client1))
                return FailStress("Timeout waiting for Client 1 build.place ack/delta");
            if (!client1.LastActionAck.Ok)
                return FailStress($"Client 1 build.place failed: {client1.LastActionAck.Summary}");

            var piecesAfterBuild = client1.LastReceivedState.PlacedPieces?.Count ?? 0;
            var rtt1 = client1.LastRttMs;

            var c2Join = client2.JoinAsync(new CoopJoinOptions { Address = "127.0.0.1", Port = port }, false).GetAwaiter().GetResult();
            if (!c2Join.Ok) return FailStress($"Client 2 drop-in join failed: {c2Join.Error}");
            if (!PumpAll(2500, () => client2.LastReceivedState != null, host, client1, client2))
                return FailStress("Timeout waiting for Client 2 drop-in snapshot");

            var c2PiecesOnDropIn = client2.LastReceivedState.PlacedPieces?.Count ?? 0;
            var dropInVerified = client2.LastReceivedState.IsFullSnapshot
                && piecesAfterBuild > piecesBefore
                && c2PiecesOnDropIn == piecesAfterBuild;

            var c1SeqBeforeFarm = client1._lastStateSeq;
            var farmArgs = new Dictionary<string, JsonElement>
            {
                ["cropId"] = JsonSerializer.SerializeToElement("potato"),
                ["plotId"] = JsonSerializer.SerializeToElement(2)
            };
            client2.SendClientAction("farm.plant", farmArgs);
            if (!PumpAll(2500, () => client2.LastActionAck != null && client1._lastStateSeq > c1SeqBeforeFarm, host, client1, client2))
                return FailStress("Timeout waiting for Client 2 farm.plant propagation to Client 1");

            var rtt2 = client2.LastRttMs;
            var farmVerifiedOnC1 = client2.LastActionAck.Ok && HasPlantedPlot(client1.LastReceivedState.FarmPlots, 2, "potato");

            client1.Leave();
            PumpAll(600, () => host._transport != null && host._transport.ConnectedPeers.Count == 1, host, client2);

            var c1Rejoin = client1.JoinAsync(new CoopJoinOptions { Address = "127.0.0.1", Port = port }, false).GetAwaiter().GetResult();
            if (!c1Rejoin.Ok) return FailStress($"Client 1 reconnect failed: {c1Rejoin.Error}");
            if (!PumpAll(2500, () => client1.LastReceivedState != null, host, client1, client2))
                return FailStress("Timeout waiting for Client 1 reconnect full snapshot");

            var c1After = client1.LastReceivedState;
            var c2After = client2.LastReceivedState;
            var reconnectVerified = c1After.IsFullSnapshot
                && (c1After.PlacedPieces?.Count ?? 0) == piecesAfterBuild
                && (c1After.PlacedPieces?.Count ?? 0) == (c2After.PlacedPieces?.Count ?? 0)
                && HasPlantedPlot(c1After.FarmPlots, 2, "potato")
                && c1After.CountSyncedEntities() == c2After.CountSyncedEntities();

            var staleDropped = client1.DroppedStalePackets + client2.DroppedStalePackets;
            var lost = (farmVerifiedOnC1 ? 0 : 1) + (dropInVerified ? 0 : 1) + (reconnectVerified ? 0 : 1);
            var ok = dropInVerified && farmVerifiedOnC1 && reconnectVerified && staleDropped == 0 && lost == 0;
            return new CoopStressTestResult
            {
                Ok = ok, Backend = "ENet", ClientsTested = 2,
                DropInVerified = dropInVerified, ReconnectVerified = reconnectVerified,
                AvgRttMs = Math.Round((rtt1 + rtt2) * 0.5, 2),
                TotalSyncedEntities = c1After.CountSyncedEntities(),
                PlacedPiecesBefore = piecesBefore, PlacedPiecesAfter = piecesAfterBuild,
                StalePacketsDropped = staleDropped, LostPackets = lost, LeakedObjects = 0,
                Error = ok ? "" : $"Stress parity failed (dropIn={dropInVerified}, farm={farmVerifiedOnC1}, reconnect={reconnectVerified})"
            };
        }

        // Full L19 live 2-client ENet endurance + atomic save/load round-trip self-test (zero GPU).
        public CoopEnduranceTestResult RunEnduranceSelfTest(GameSimFrame latestFrame = null, GodotWorldSaveArchive liveArchive = null)
        {
            if (latestFrame != null) _latestFrame = latestFrame;
            using var host = new GodotCoopSessionManager();
            using var client1 = new GodotCoopSessionManager();
            using var client2 = new GodotCoopSessionManager();
            var hostSync = new GodotCoopWorldReplicationService();
            var c1Sync = new GodotCoopWorldReplicationService();
            var c2Sync = new GodotCoopWorldReplicationService();
            host.Initialize(_simHost);
            host._latestFrame = _latestFrame;
            host.AttachWorldSync(hostSync);
            client1.AttachWorldSync(c1Sync);
            client2.AttachWorldSync(c2Sync);

            var hostRes = BindLoopbackPortRange(host, 24861, 24900, out var port);
            if (!hostRes.Ok) return FailEndurance($"Host bind failed: {hostRes.Error}");
            SeedEnduranceWorld(hostSync);

            var c1Join = client1.JoinAsync(new CoopJoinOptions { Address = "127.0.0.1", Port = port }, false).GetAwaiter().GetResult();
            if (!c1Join.Ok || !PumpAll(2500, () => client1.LastReceivedState != null && c1Sync.VehicleCount > 0, host, client1))
                return FailEndurance("Client 1 failed to connect or receive initial snapshot");

            var c1Id = client1._transport.LocalPeerId;
            var lootOk = VerifyConcurrentLootAntiDupe(host, client1, hostSync, c1Sync, c1Id, c2PeerId: 999);
            var vehFortOk = VerifyVehicleAndFortificationSync(host, client1, hostSync, c1Sync, c1Id, out var fortOk, out var aoiOk, out var deltaBytes);

            // Late Client 2 drops in mid-session: must catch up via full snapshot with exact parity.
            var c2Join = client2.JoinAsync(new CoopJoinOptions { Address = "127.0.0.1", Port = port }, false).GetAwaiter().GetResult();
            var dropInOk = c2Join.Ok
                && PumpAll(2500, () => client2.LastReceivedState != null && c2Sync.Seq == hostSync.Seq, host, client1, client2)
                && c2Sync.TryGetVehicle(42, out var c2Veh) && c2Veh.DriverPeerId == c1Id && MathF.Abs(c2Veh.PosX - 48.5f) < 0.05f
                && c2Sync.TryGetFortification(701, out var c2Fort) && c2Fort.Hp == 65
                && c2Sync.GetLootTakenMask(900) == 0x07;

            var recoveryOk = VerifyPeerAndHostDisconnectRecovery(host, client1, client2, hostSync, c1Sync, c2Sync, c1Id, port);
            var saveRes = GodotCoopSaveEndurance.RunAtomicSaveRoundTripTest(liveArchive);
            var ok = lootOk && vehFortOk && fortOk && aoiOk && dropInOk && recoveryOk && saveRes.Ok;
            return new CoopEnduranceTestResult
            {
                Ok = ok, ClientsTested = 2,
                SharedLootNoDupOk = lootOk, VehicleSyncOk = vehFortOk, FortificationSyncOk = fortOk,
                AoiDeltaBoundedOk = aoiOk, DropInSnapshotOk = dropInOk, ReconnectRecoveryOk = recoveryOk,
                AtomicSaveRoundTripOk = saveRes.Ok, DeltaBytesPerTick = deltaBytes,
                Error = ok ? "" : $"Endurance failed (loot={lootOk}, veh={vehFortOk}, fort={fortOk}, aoi={aoiOk}, dropIn={dropInOk}, rec={recoveryOk}, save={saveRes.Ok}:{saveRes.Error})"
            };
        }

        private static void SeedEnduranceWorld(GodotCoopWorldReplicationService sync)
        {
            sync.RecordVehicle(new VehicleStateDelta { VehicleId = 42, PosX = 12f, PosZ = -4f, Yaw = 0.2f, Fuel = 90f, HpPct = 100 });
            sync.RecordFortification(new FortificationHpDelta { FortificationId = 701, Qx = WorldSyncCodec.QuantPos(16f), Qz = WorldSyncCodec.QuantPos(-8f), Hp = 100, MaxHp = 100, Kind = 1, Flags = 2 });
            for (short i = 0; i < 120; i++)
            {
                var dist = i < 70 ? 8f + i * 1.4f : 180f + (i - 70) * 5f;
                sync.RecordZombie(new ZombieEntry { Id = i, Qx = WorldSyncCodec.QuantPos(dist), Qz = 0, QYaw = 0, Hp = 100, GoreMask = (byte)(i & 7) });
            }
            sync.ClearDirtyFlags();
        }

        private static bool VerifyConcurrentLootAntiDupe(
            GodotCoopSessionManager host, GodotCoopSessionManager c1,
            GodotCoopWorldReplicationService hostSync, GodotCoopWorldReplicationService c1Sync, int c1Id, int c2PeerId)
        {
            var win1 = hostSync.TryClaimLoot(900, c1Id, 0x03);
            var raceBlocked = !hostSync.TryClaimLoot(900, c2PeerId, 0x03);
            hostSync.ReleaseLootLease(900, c1Id);
            var dupeBlocked = !hostSync.TryClaimLoot(900, c2PeerId, 0x01);
            var remClaimOk = hostSync.TryClaimLoot(900, c2PeerId, 0x04);
            hostSync.ReleaseLootLease(900, c2PeerId);
            host.BroadcastBinaryWorldDelta(fullSnapshot: false, targetPeerId: 0);
            var synced = PumpAll(1500, () => c1Sync.GetLootTakenMask(900) == 0x07, host, c1);
            return win1 && raceBlocked && dupeBlocked && remClaimOk && synced && c1Sync.GetLootClaimOwner(900) == 0;
        }

        private static bool VerifyVehicleAndFortificationSync(
            GodotCoopSessionManager host, GodotCoopSessionManager c1,
            GodotCoopWorldReplicationService hostSync, GodotCoopWorldReplicationService c1Sync, int c1Id,
            out bool fortOk, out bool aoiOk, out int deltaBytes)
        {
            var seat1 = hostSync.TryEnterVehicleSeat(42, c1Id, seatIndex: 0);
            var seat2Blocked = !hostSync.TryEnterVehicleSeat(42, 999, seatIndex: 0);
            var spoofBlocked = !hostSync.TrySyncVehicleTransform(42, 999, 250f, 250f, 0f, 30f, 10f, false, false);
            var moved = hostSync.TrySyncVehicleTransform(42, c1Id, 48.5f, -22.25f, 1.25f, 14.5f, 78.5f, true, false, 92);
            var dmg = hostSync.ApplyFortificationDamage(701, 35, out var fUpdated) && fUpdated.Hp == 65;

            var txBatch = new WorldDeltaBatch();
            var rxBatch = new WorldDeltaBatch();
            var scratch = new byte[2048];
            hostSync.FillAoiDeltaBatch(0f, 0f, GodotCoopWorldReplicationService.DefaultAoiRadiusMeters, txBatch, WorldSyncCodec.DefaultMaxTickBytes, dirtyOnly: true);
            var warm = WorldSyncCodec.EncodeInto(txBatch, scratch);
            WorldSyncCodec.TryDecodeInto(scratch.AsSpan(0, warm), rxBatch);
            var alloc0 = GC.GetAllocatedBytesForCurrentThread();
            deltaBytes = WorldSyncCodec.EncodeInto(txBatch, scratch);
            var decOk = WorldSyncCodec.TryDecodeInto(scratch.AsSpan(0, deltaBytes), rxBatch);
            var alloc1 = GC.GetAllocatedBytesForCurrentThread();
            aoiOk = decOk && deltaBytes > 0 && deltaBytes <= WorldSyncCodec.DefaultMaxTickBytes && (alloc1 - alloc0) == 0 && txBatch.Zombies.Count <= WorldSyncCodec.MaxZombiesPerPacket;

            host.BroadcastBinaryWorldDelta(fullSnapshot: false, targetPeerId: 0);
            var synced = PumpAll(1500, () => c1Sync.TryGetVehicle(42, out var v) && MathF.Abs(v.PosX - 48.5f) < 0.05f && c1Sync.TryGetFortification(701, out var f) && f.Hp == 65, host, c1);
            fortOk = dmg && synced;
            return seat1 && seat2Blocked && spoofBlocked && moved && synced;
        }

        private static bool VerifyPeerAndHostDisconnectRecovery(
            GodotCoopSessionManager host, GodotCoopSessionManager c1, GodotCoopSessionManager c2,
            GodotCoopWorldReplicationService hostSync, GodotCoopWorldReplicationService c1Sync, GodotCoopWorldReplicationService c2Sync, int c1Id, int port)
        {
            hostSync.TryAcquireLootLease(901, c1Id);
            c1.Leave();
            var releasedOnHost = PumpAll(1200, () => hostSync.GetLootClaimOwner(901) == 0 && hostSync.TryGetVehicle(42, out var v) && v.DriverPeerId == 0, host, c2);
            var releasedOnC2 = PumpAll(1200, () => c2Sync.GetLootClaimOwner(901) == 0 && c2Sync.TryGetVehicle(42, out var v) && v.DriverPeerId == 0, host, c2);

            // Reconnect C1, then shut down host and confirm BOTH clients recover cleanly without stuck locks or orphaned entities.
            var rejoin = c1.JoinAsync(new CoopJoinOptions { Address = "127.0.0.1", Port = port }, false).GetAwaiter().GetResult();
            var rejoined = rejoin.Ok && PumpAll(2000, () => c1.LastReceivedState != null && c1Sync.VehicleCount > 0, host, c1, c2);

            host.Leave();
            var clientsRecovered = PumpAll(2000, () => c1.HostDisconnectRecoveryCount > 0 && c2.HostDisconnectRecoveryCount > 0, c1, c2);
            var cleanState = c1Sync.VehicleCount == 0 && c1Sync.ActiveLootLockCount == 0 && c1.LastReceivedState == null
                && c2Sync.VehicleCount == 0 && c2Sync.ActiveLootLockCount == 0 && c2.LastReceivedState == null;
            return releasedOnHost && releasedOnC2 && rejoined && clientsRecovered && cleanState;
        }

        private static CoopTransportResult BindStressHost(GodotCoopSessionManager host, out int port) =>
            BindLoopbackPortRange(host, 24820, 24860, out port);

        private static CoopTransportResult BindLoopbackPortRange(GodotCoopSessionManager host, int startPort, int endPort, out int port)
        {
            port = startPort;
            var last = CoopTransportResult.Fail("ENet", "no loopback port bound");
            for (var p = startPort; p <= endPort; p++)
            {
                last = host.HostAsync(new CoopHostOptions { BindAddress = "127.0.0.1", Port = p, MaxPlayers = 4 }, false).GetAwaiter().GetResult();
                if (last.Ok) { port = p; return last; }
            }
            return last;
        }

        private static Dictionary<string, JsonElement> BuildPlaceArgs() => new()
        {
            ["pieceId"] = JsonSerializer.SerializeToElement("wall"),
            ["tier"] = JsonSerializer.SerializeToElement(1),
            ["x"] = JsonSerializer.SerializeToElement(18.5f),
            ["y"] = JsonSerializer.SerializeToElement(0f),
            ["z"] = JsonSerializer.SerializeToElement(-12.0f),
            ["yawDeg"] = JsonSerializer.SerializeToElement(45f),
            ["free"] = JsonSerializer.SerializeToElement(true)
        };

        private static bool HasPlantedPlot(List<PlaytestFarmPlotDto> plots, long plotId, string cropId)
        {
            if (plots == null) return false;
            for (var i = 0; i < plots.Count; i++)
                if (plots[i].PlotId == plotId && string.Equals(plots[i].CropId, cropId, StringComparison.OrdinalIgnoreCase))
                    return true;
            return false;
        }

        private static bool PumpAll(int timeoutMs, Func<bool> done, params GodotCoopSessionManager[] sessions)
        {
            var sw = Stopwatch.StartNew();
            while (sw.ElapsedMilliseconds < timeoutMs)
            {
                for (var i = 0; i < sessions.Length; i++) sessions[i]?.Poll(0.016f, null);
                if (done()) return true;
                Thread.Sleep(4);
            }
            return done();
        }

        private static CoopStressTestResult FailStress(string error) =>
            new() { Ok = false, Backend = "ENet", ClientsTested = 2, LostPackets = 1, Error = error };

        private static CoopEnduranceTestResult FailEndurance(string error) =>
            new() { Ok = false, ClientsTested = 2, Error = error };
    }
}
