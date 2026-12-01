// GodotCoopResilienceSystem.SelfTest.cs — Isolated zero-GPU deterministic self-tests for G57
// covering direct-control leases & resource locks, 45s disconnect/reconnect token recovery,
// 140m AOI zombie relevancy pruning (>50%), speed/pause voting, and keybind swap + JSON save.
using System.Collections.Generic;
using System.IO;
using Godot;

namespace Zombera.GodotSpike
{
    public sealed partial class GodotCoopResilienceSystem
    {
        public CoopResilienceSelfTestResult RunHeadlessSelfTest()
        {
            bool leasesLocksOk = VerifyLeasesAndLocks();
            bool reconnectOk = VerifyDisconnectReconnectGrace();
            bool aoiFilterOk = VerifyAoiZombieFiltering();
            bool speedVoteOk = VerifySpeedAndPauseVoting();
            bool remapSaveOk = VerifyKeybindRemapAndPersistence(out int keybindCount);
            bool hudWidgetsOk = VerifyCoopHudAndKeybindsUi();
            bool ok = leasesLocksOk && reconnectOk && aoiFilterOk && speedVoteOk && remapSaveOk && hudWidgetsOk && keybindCount >= 25;

            return new CoopResilienceSelfTestResult(
                ok, leasesLocksOk, reconnectOk, aoiFilterOk, speedVoteOk, keybindCount, remapSaveOk, hudWidgetsOk);
        }

        private static bool VerifyLeasesAndLocks()
        {
            var sim = new GodotCoopResilienceSystem();
            sim.RegisterPeer(1, Vector2.Zero);
            sim.RegisterPeer(2, new Vector2(10f, 0f));

            bool p1GotAlpha = sim.TryAcquireDirectControlLease(1, "unit_alpha", out _);
            bool p2BlockedAlpha = !sim.TryAcquireDirectControlLease(2, "unit_alpha", out int lockedBy) && lockedBy == 1;
            bool p1SwitchedBeta = sim.TryAcquireDirectControlLease(1, "unit_beta", out _);
            bool p2NowGetsAlpha = sim.TryAcquireDirectControlLease(2, "unit_alpha", out _);

            bool p1LockedCrate = sim.TryAcquireResourceLock(1, "crate_07", ResourceLockKind.Container, out _);
            bool p2BlockedCrate = !sim.TryAcquireResourceLock(2, "crate_07", ResourceLockKind.Container, out int holder) && holder == 1;
            bool p1LockedCar = sim.TryAcquireResourceLock(1, "veh_01", ResourceLockKind.Vehicle, out _);
            bool p2BlockedCar = !sim.TryAcquireResourceLock(2, "veh_01", ResourceLockKind.Vehicle, out _);
            bool p1ReleasedCrate = sim.ReleaseResourceLock(1, "crate_07");
            bool p2TookCrate = sim.TryAcquireResourceLock(2, "crate_07", ResourceLockKind.Container, out _);

            // Untouched lease times out after 15s
            sim.Tick(20.0f);
            bool expiredClean = sim.ActiveLeaseCount == 0;

            return p1GotAlpha && p2BlockedAlpha && p1SwitchedBeta && p2NowGetsAlpha
                && p1LockedCrate && p2BlockedCrate && p1LockedCar && p2BlockedCar
                && p1ReleasedCrate && p2TookCrate && expiredClean;
        }

        private static bool VerifyDisconnectReconnectGrace()
        {
            var sim = new GodotCoopResilienceSystem();
            var p2 = sim.RegisterPeer(2, new Vector2(50f, 30f));
            sim.RegisterPeer(3, new Vector2(55f, 30f));
            var p4 = sim.RegisterPeer(4, new Vector2(-40f, 10f));

            sim.TryAcquireDirectControlLease(2, "unit_bravo", out _);
            sim.TryAcquireResourceLock(2, "bench_01", ResourceLockKind.Workbench, out _);
            sim.TryAcquireDirectControlLease(4, "unit_delta", out _);

            // Peer 2 disconnects: workbench lock drops immediately, unit lease held for 45s grace
            sim.MarkPeerDisconnected(2, graceWindowSec: 45.0f);
            sim.MarkPeerDisconnected(4, graceWindowSec: 45.0f);
            bool benchFreed = sim.GetResourceLockHolder("bench_01") == 0;
            sim.Tick(20.0f);
            bool unitProtectedInGrace = !sim.TryAcquireDirectControlLease(3, "unit_bravo", out _);

            // Peer 2 reconnects within grace under a new peer ID and reclaims unit_bravo
            bool reconnected = sim.TryReconnectPeer(p2.ReconnectToken, newPeerId: 9, out var restored);
            bool leaseTransferred = restored != null && sim.GetLeaseOwner("unit_bravo") == 9;

            // Peer 4 exceeds 45s grace -> token rejected and unit_delta auto-released
            sim.Tick(30.0f);
            bool expiredRejected = !sim.TryReconnectPeer(p4.ReconnectToken, newPeerId: 10, out _);
            bool deltaReleased = sim.GetLeaseOwner("unit_delta") == 0;

            return benchFreed && unitProtectedInGrace && reconnected && leaseTransferred
                && expiredRejected && deltaReleased;
        }

        private static bool VerifyAoiZombieFiltering()
        {
            var sim = new GodotCoopResilienceSystem();
            sim.RegisterPeer(1, Vector2.Zero);

            var zombies = new Vector2[100];
            for (int i = 0; i < zombies.Length; i++)
                zombies[i] = new Vector2(10f + i * 4.0f, 0f); // 10m .. 406m

            var relevant = new List<int>(64);
            var res = sim.FilterZombiesForPeer(1, zombies, relevant, DefaultAoiRadiusMeters);

            bool allWithinRadius = true;
            for (int i = 0; i < relevant.Count; i++)
                if (zombies[relevant[i]].Length() > DefaultAoiRadiusMeters + 0.01f) allWithinRadius = false;

            return res.NearCount > 0 && res.MidCount > 0 && res.FarCount > 0
                && res.PrunedPct > 50.0f && relevant.Count == res.RelevantZombies && allWithinRadius;
        }

        private static bool VerifySpeedAndPauseVoting()
        {
            var sim = new GodotCoopResilienceSystem();
            sim.RegisterPeer(1, Vector2.Zero);
            sim.RegisterPeer(2, Vector2.Zero);
            sim.RegisterPeer(3, Vector2.Zero);

            sim.CastSpeedVote(1, 2.0f);
            sim.CastSpeedVote(2, 2.0f);
            float nonUnanimous = sim.CastSpeedVote(3, 1.0f);
            bool heldAt1x = Mathf.Abs(nonUnanimous - 1.0f) < 0.01f && sim.CurrentSpeedVote.UnanimousRequired;

            float unanimous2x = sim.CastSpeedVote(3, 2.0f);
            bool hit2x = Mathf.Abs(unanimous2x - 2.0f) < 0.01f;

            sim.CastSpeedVote(1, 4.0f);
            sim.CastSpeedVote(2, 4.0f);
            float unanimous4x = sim.CastSpeedVote(3, 4.0f);
            bool hit4x = Mathf.Abs(unanimous4x - 4.0f) < 0.01f;

            float emergencyPause = sim.CastSpeedVote(2, 0.0f);
            bool pausedImmediate = emergencyPause <= 0.01f;

            return heldAt1x && hit2x && hit4x && pausedImmediate;
        }

        private static bool VerifyKeybindRemapAndPersistence(out int count)
        {
            string tempPath = @"A:\ZomberaTemp\worldsim-cache\keybinds-selftest-g57.json";
            var svc = new GodotKeybindRemappingService(tempPath);
            count = svc.Count;

            bool remapped = svc.RemapAction("Interact", Key.E, out string swapped);
            bool swappedClean = remapped && swapped == "Loot"
                && svc.GetBoundKey("Interact") == Key.E
                && svc.GetBoundKey("Loot") == Key.F;

            bool saved = svc.SaveToDisk();
            var reloaded = new GodotKeybindRemappingService(tempPath);
            bool loaded = reloaded.LoadFromDisk();
            bool roundTripOk = saved && loaded
                && reloaded.GetBoundKey("Interact") == Key.E
                && reloaded.GetBoundKey("Loot") == Key.F;

            reloaded.ResetToDefaults();
            bool resetOk = reloaded.GetBoundKey("Interact") == Key.F && reloaded.GetBoundKey("Loot") == Key.E;

            try { if (File.Exists(tempPath)) File.Delete(tempPath); } catch { }
            return swappedClean && roundTripOk && resetOk;
        }

        private static bool VerifyCoopHudAndKeybindsUi()
        {
            var sim = new GodotCoopResilienceSystem();
            sim.Initialize();
            var p2 = sim.RegisterPeer(2, new Vector2(12f, 0f));

            var zombies = new Vector2[40];
            for (int i = 0; i < zombies.Length; i++) zombies[i] = new Vector2(i * 8f, 0f);
            sim.FilterZombiesForPeer(1, zombies, new List<int>(32));

            var pill = new GodotCoopStatusHudPill();
            pill.Initialize(null, sim);
            bool roleAndAoiOk = pill.RolePingText.Contains("HOST") && pill.AoiSummaryText.StartsWith("AOI ") && !pill.GraceBarVisible;

            sim.MarkPeerDisconnected(2, graceWindowSec: 45.0f);
            sim.Tick(5.0f);
            pill.RefreshNow();
            bool graceShownOk = pill.GraceBarVisible && pill.GraceRemainingSec > 39f && pill.GraceRemainingSec <= 40.5f;

            sim.TryReconnectPeer(p2.ReconnectToken, newPeerId: 2, out _);
            sim.CastSpeedVote(1, 0.0f);
            pill.RefreshNow();
            bool reconnectAndVoteOk = !pill.GraceBarVisible && pill.SpeedVoteText == "PAUSED";
            pill.Free();

            string uiTempPath = @"A:\ZomberaTemp\worldsim-cache\keybinds-ui-selftest-g57.json";
            var kbSvc = new GodotKeybindRemappingService(uiTempPath);
            var panel = new GodotKeybindsUiPanel();
            panel.Initialize(null, kbSvc);
            panel.Open();
            panel.BeginCapture("BuildMode");
            bool captured = panel.ApplyCapturedKey(Key.V);
            bool swapOk = captured && kbSvc.GetBoundKey("BuildMode") == Key.V && kbSvc.GetBoundKey("Takedown") == Key.B;
            bool rowsOk = panel.RowCount == 25 && panel.IsOpen && panel.StatusBannerText.Contains("swapped");
            panel.ResetAllToDefaults();
            bool resetOk = kbSvc.GetBoundKey("BuildMode") == Key.B && kbSvc.GetBoundKey("Takedown") == Key.V;
            panel.Close();
            panel.Free();
            try { if (File.Exists(uiTempPath)) File.Delete(uiTempPath); } catch { }

            return roleAndAoiOk && graceShownOk && reconnectAndVoteOk && rowsOk && swapOk && resetOk;
        }
    }
}
