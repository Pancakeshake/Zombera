#region

using System.Collections.Generic;
using System.Diagnostics;
using UnityEngine;
using Zombera.AI;
using Zombera.Characters;
using Zombera.Core;
using Zombera.Data;
using Zombera.Debugging;
using Zombera.Debugging.DebugLogging;

#endregion

namespace Zombera.Systems
{
    /// <summary>
    ///     Bounded wave-spawn queue. Ambient, catch-up and horde-pulse waves enqueue their granted count instead
    ///     of paying every placement in the frame that decided the wave; the drain spends a small per-frame
    ///     budget on the existing per-zombie path and emits the wave log once a wave's last request has drained.
    /// </summary>
    public sealed partial class ZombieManager
    {
        private const int SpawnQueueCapacity = 512;
        private const int SpawnWaveSlotCount = 32;

        private struct SpawnQueueRequest
        {
            public ZombieType ZombieType;
            public Vector3 Center;
            public float Radius;
            public Vector3 PlayerPosition;
            public bool HasPlayerPosition;
            public int WaveId;
            public int WaveSlot;
        }

        // Per-wave aggregates, written by the drain. A slot is free while Pending is zero, so the arrays are a
        // fixed-size pool: no wave ever allocates, and the log can be emitted after the frame that decided it.
        private struct SpawnWaveStats
        {
            public int Requested;
            public int Pending;
            public int Spawned;
            public int Attempts;
            public int Rejections;
            public int RejectCapsule;
            public int RejectBuilding;
            public int RejectPath;
            public int ProjectFailures;
            public float StartTime;
            public int WaveId;
            public ZombieType SpawnType;
        }

        private readonly SpawnQueueRequest[] _spawnQueue = new SpawnQueueRequest[SpawnQueueCapacity];
        private readonly SpawnWaveStats[] _spawnWaveStats = new SpawnWaveStats[SpawnWaveSlotCount];
        private readonly List<ZombieController>[] _spawnWaveZombies = CreateSpawnWaveBuffers();
        private int _spawnQueueHead;
        private int _spawnQueueCount;
        private int _nextSpawnWaveId = 1;

        private static List<ZombieController>[] CreateSpawnWaveBuffers()
        {
            var buffers = new List<ZombieController>[SpawnWaveSlotCount];

            for (var i = 0; i < buffers.Length; i++) buffers[i] = new List<ZombieController>(8);

            return buffers;
        }

        /// <summary>
        ///     Queues up to <paramref name="count" /> requests for one decided wave and returns how many were
        ///     accepted. The caller refunds any shortfall; zero means no slot or no queue room was available.
        /// </summary>
        private int EnqueueSpawnWave(ZombieType spawnType, Vector3 centerPosition, int count, float radius)
        {
            if (count <= 0) return 0;
            if (_spawnQueueCount >= SpawnQueueCapacity) return 0;

            var slot = FindFreeSpawnWaveSlot();
            if (slot < 0) return 0;

            var queuedCount = Mathf.Min(count, SpawnQueueCapacity - _spawnQueueCount);
            var hasPlayerPosition = TryResolvePlayerPosition(out var playerPosition);
            var waveId = _nextSpawnWaveId++;

            _spawnWaveStats[slot] = new SpawnWaveStats
            {
                Requested = queuedCount,
                Pending = queuedCount,
                StartTime = Time.realtimeSinceStartup,
                WaveId = waveId,
                SpawnType = spawnType
            };
            _spawnWaveZombies[slot].Clear();

            for (var i = 0; i < queuedCount; i++)
            {
                var tail = (_spawnQueueHead + _spawnQueueCount) % SpawnQueueCapacity;
                _spawnQueue[tail] = new SpawnQueueRequest
                {
                    ZombieType = spawnType,
                    Center = centerPosition,
                    Radius = radius,
                    PlayerPosition = playerPosition,
                    HasPlayerPosition = hasPlayerPosition,
                    WaveId = waveId,
                    WaveSlot = slot
                };
                _spawnQueueCount++;
            }

            return queuedCount;
        }

        private int FindFreeSpawnWaveSlot()
        {
            for (var i = 0; i < SpawnWaveSlotCount; i++)
                if (_spawnWaveStats[i].Pending <= 0)
                    return i;

            return -1;
        }

        /// <summary>
        ///     One bounded drain pass, called from Update. The first request always runs so a zero or already
        ///     elapsed millisecond budget can never stall the queue; the pass then stops on either limit.
        /// </summary>
        private void DrainSpawnQueue()
        {
            if (_spawnQueueCount <= 0) return;

            using (PerfTrace.Measure("Zombie: spawn queue drain", this, log: false))
            {
                var budgetTicks = (long)(Mathf.Max(0f, spawnQueueBudgetMs) * 0.001 * Stopwatch.Frequency);
                var maxPerFrame = Mathf.Max(1, spawnQueueMaxPerFrame);
                var startTicks = Stopwatch.GetTimestamp();
                var drained = 0;

                while (_spawnQueueCount > 0 && drained < maxPerFrame)
                {
                    // Guaranteed progress: only the second and later requests can be stopped by the clock.
                    if (drained > 0 && Stopwatch.GetTimestamp() - startTicks >= budgetTicks) break;

                    DrainSpawnRequest();
                    drained++;
                }
            }
        }

        private void DrainSpawnRequest()
        {
            var request = _spawnQueue[_spawnQueueHead];
            _spawnQueueHead = (_spawnQueueHead + 1) % SpawnQueueCapacity;
            _spawnQueueCount--;

            var attemptsBefore = _spawnPlaceAttempts;
            var rejectionsBefore = _spawnPlaceRejections;
            var capsuleBefore = _spawnPlaceRejectCapsule;
            var buildingBefore = _spawnPlaceRejectBuilding;
            var pathBefore = _spawnPlaceRejectPath;
            var projectBefore = _spawnPlaceProjectFailures;

            var spawned = false;
            var runtimeSpawner = GetRuntimeZombieSpawner();

            if (runtimeSpawner != null)
            {
                // Same per-zombie path and scope label as the synchronous wave, so a capture still attributes it.
                using (PerfTrace.Measure("Zombie: spawn iteration", this, log: false))
                {
                    spawned = SpawnSingleZombie(runtimeSpawner, request.ZombieType, request.Center,
                        request.Radius, request.PlayerPosition, request.HasPlayerPosition,
                        _spawnWaveZombies[request.WaveSlot]);
                }
            }

            RecordSpawnRequestResult(request.WaveSlot, spawned, attemptsBefore, rejectionsBefore, capsuleBefore,
                buildingBefore, pathBefore, projectBefore);

            // Budget credit was granted when the wave was decided, so return the request that never became one.
            if (!spawned) OutbreakGate.RefundSpawnBudget(1);
        }

        private void RecordSpawnRequestResult(int slot, bool spawned, int attemptsBefore, int rejectionsBefore,
            int capsuleBefore, int buildingBefore, int pathBefore, int projectBefore)
        {
            _spawnWaveStats[slot].Attempts += _spawnPlaceAttempts - attemptsBefore;
            _spawnWaveStats[slot].Rejections += _spawnPlaceRejections - rejectionsBefore;
            _spawnWaveStats[slot].RejectCapsule += _spawnPlaceRejectCapsule - capsuleBefore;
            _spawnWaveStats[slot].RejectBuilding += _spawnPlaceRejectBuilding - buildingBefore;
            _spawnWaveStats[slot].RejectPath += _spawnPlaceRejectPath - pathBefore;
            _spawnWaveStats[slot].ProjectFailures += _spawnPlaceProjectFailures - projectBefore;

            if (spawned) _spawnWaveStats[slot].Spawned++;

            _spawnWaveStats[slot].Pending--;

            if (_spawnWaveStats[slot].Pending > 0) return;

            CompleteSpawnWave(slot);
        }

        private void CompleteSpawnWave(int slot)
        {
            var stats = _spawnWaveStats[slot];
            var spawnedZombies = _spawnWaveZombies[slot];

            if (LogZombieSpawnWaves) LogSpawnWaveCompleted(stats);

            // Register dense waves as hordes once the whole wave is on the ground, like the synchronous path did.
            if (spawnedZombies.Count > 0 && stats.SpawnType != null && stats.SpawnType.hordeAffinity > 0f)
            {
                var runtimeHordeManager = GetRuntimeHordeManager();
                if (runtimeHordeManager != null) runtimeHordeManager.CreateHorde(spawnedZombies);
            }

            spawnedZombies.Clear();
            _spawnWaveStats[slot] = default;
        }

        private void LogSpawnWaveCompleted(SpawnWaveStats stats)
        {
            var waveMs = (Time.realtimeSinceStartup - stats.StartTime) * 1000f;
            DebugLogger.Log(LogCategory.World,
                "[ZombieManager] wave requested=" + stats.Requested
                + " spawned=" + stats.Spawned
                + " attempts=" + stats.Attempts
                + " rejected=" + stats.Rejections
                + " (capsule=" + stats.RejectCapsule
                + " building=" + stats.RejectBuilding
                + " path=" + stats.RejectPath
                + " projectFail=" + stats.ProjectFailures + ")"
                + " waveMs=" + waveMs.ToString("F2")
                + " waveId=" + stats.WaveId, this);
        }

        /// <summary>
        ///     Drops every pending request. <paramref name="refundOutstanding" /> is false for a session reset
        ///     (the gate's own reset owns the budget then) and true when suppression cancels live waves.
        /// </summary>
        private void ClearSpawnQueue(bool refundOutstanding)
        {
            if (refundOutstanding && _spawnQueueCount > 0)
                OutbreakGate.RefundSpawnBudget(_spawnQueueCount);

            _spawnQueueHead = 0;
            _spawnQueueCount = 0;

            for (var i = 0; i < SpawnWaveSlotCount; i++)
            {
                _spawnWaveStats[i] = default;
                _spawnWaveZombies[i].Clear();
            }
        }
    }
}
