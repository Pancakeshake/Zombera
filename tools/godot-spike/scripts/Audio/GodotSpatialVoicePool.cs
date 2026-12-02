// GodotSpatialVoicePool.cs — Lane L18 strict <=12 concurrent AudioStreamPlayer3D spatial voice pool
// with priority + distance voice stealing, per-category headroom capping (anti-clipping for 24+ zombies),
// zero-allocation per-entity cooldown ring, and 100% silent zero-Play Dummy-driver operation.

using System;
using Godot;

namespace Zombera.GodotSpike
{
    public enum SpatialVoiceCategory
    {
        Weapon = 0,
        Melee = 1,
        Footstep = 2,
        ZombieGroan = 3,
        ZombieAttack = 4,
        HordeSwell = 5,
        Environment = 6,
        Vehicle = 7
    }

    public readonly struct SpatialVoiceRequest
    {
        public readonly AudioStream Stream;
        public readonly Vector3 WorldPos;
        public readonly Vector3 ListenerPos;
        public readonly float MaxDistanceM;
        public readonly float UnitSizeM;
        public readonly AudioStreamPlayer3D.AttenuationModelEnum AttenuationModel;
        public readonly float VolumeDb;
        public readonly float PitchScale;
        public readonly float CutoffHz;
        public readonly float DurationSec;
        public readonly int Priority;
        public readonly SpatialVoiceCategory Category;
        public readonly int SourceEntityId;

        public SpatialVoiceRequest(
            AudioStream stream, Vector3 worldPos, Vector3 listenerPos,
            float maxDistanceM, float unitSizeM, AudioStreamPlayer3D.AttenuationModelEnum model,
            float volumeDb, float pitchScale, float cutoffHz, float durationSec,
            int priority, SpatialVoiceCategory category, int sourceEntityId = 0)
        {
            Stream = stream;
            WorldPos = worldPos;
            ListenerPos = listenerPos;
            MaxDistanceM = maxDistanceM;
            UnitSizeM = unitSizeM;
            AttenuationModel = model;
            VolumeDb = volumeDb;
            PitchScale = pitchScale;
            CutoffHz = cutoffHz;
            DurationSec = durationSec;
            Priority = priority;
            Category = category;
            SourceEntityId = sourceEntityId;
        }
    }

    public sealed class GodotSpatialVoicePool
    {
        public const int MaxVoices = 12;
        public const int MaxConcurrentZombieGroans = 5;
        public const int MaxConcurrentFootsteps = 3;
        private const int CooldownTableSize = 64;

        private struct VoiceSlot
        {
            public bool Active;
            public float StartTimeSec;
            public float EndTimeSec;
            public int Priority;
            public float DistanceSq;
            public SpatialVoiceCategory Category;
            public int SourceEntityId;
        }

        private struct EntityCooldownEntry
        {
            public int EntityId;
            public float ReadyAtSec;
        }

        private readonly AudioStreamPlayer3D[] _players = new AudioStreamPlayer3D[MaxVoices];
        private readonly VoiceSlot[] _slots = new VoiceSlot[MaxVoices];
        private readonly EntityCooldownEntry[] _entityCooldowns = new EntityCooldownEntry[CooldownTableSize];

        private Node3D _root;
        private bool _isDummyDriver;
        private float _clockSec;
        private int _cooldownCursor;

        public int PoolCap => MaxVoices;
        public int PlayerCount => _root == null ? 0 : MaxVoices;
        public int ActiveVoiceCount { get; private set; }
        public int PeakConcurrentVoices { get; private set; }
        public int PlayedCount { get; private set; }
        public int StolenCount { get; private set; }
        public int DroppedCount { get; private set; }
        public int DummySuppressedPlays { get; private set; }
        public bool IsDummyDriver => _isDummyDriver;

        public void Initialize(Node3D parent, bool isDummyDriver)
        {
            if (parent == null || _root != null) return;
            _isDummyDriver = isDummyDriver;
            _clockSec = 0f;
            _root = parent;

            var bus = GodotAudioDriverGuard.ResolveSafeBus("SFX");
            for (var i = 0; i < MaxVoices; i++)
            {
                var p = new AudioStreamPlayer3D
                {
                    Name = $"SpatialSfx3D_{i}",
                    Bus = bus,
                    VolumeDb = -3.0f,
                    UnitSize = 4.8f,
                    MaxDistance = 48f,
                    AttenuationModel = AudioStreamPlayer3D.AttenuationModelEnum.InverseSquareDistance,
                    AttenuationFilterCutoffHz = 5200f,
                    AttenuationFilterDb = -18f
                };
                _root.AddChild(p);
                _players[i] = p;
                _slots[i] = default;
            }
            Array.Clear(_entityCooldowns, 0, _entityCooldowns.Length);
        }

        public void Shutdown()
        {
            for (var i = 0; i < MaxVoices; i++)
            {
                var p = _players[i];
                if (p != null && GodotObject.IsInstanceValid(p))
                {
                    if (p.Playing) p.Stop();
                    p.Stream = null;
                }
                _players[i] = null;
                _slots[i] = default;
            }
            Array.Clear(_entityCooldowns, 0, _entityCooldowns.Length);
            ActiveVoiceCount = 0;
            _root = null;
        }

        public void AdvanceClock(float dt)
        {
            if (dt <= 0f) return;
            _clockSec += dt;
            ReclaimExpiredVoices();
        }

        public bool TryConsumeEntityCooldown(int entityId, float cooldownSec)
        {
            if (entityId == 0 || cooldownSec <= 0f) return true;
            for (var i = 0; i < CooldownTableSize; i++)
            {
                if (_entityCooldowns[i].EntityId != entityId) continue;
                if (_clockSec < _entityCooldowns[i].ReadyAtSec) return false;
                _entityCooldowns[i].ReadyAtSec = _clockSec + cooldownSec;
                return true;
            }
            _entityCooldowns[_cooldownCursor] = new EntityCooldownEntry
            {
                EntityId = entityId,
                ReadyAtSec = _clockSec + cooldownSec
            };
            _cooldownCursor = (_cooldownCursor + 1) % CooldownTableSize;
            return true;
        }

        public int CountActiveCategory(SpatialVoiceCategory category)
        {
            var count = 0;
            for (var i = 0; i < MaxVoices; i++)
                if (_slots[i].Active && _slots[i].Category == category) count++;
            return count;
        }

        public bool TryPlay(in SpatialVoiceRequest req)
        {
            if (_root == null) return false;
            ReclaimExpiredVoices();

            var distSq = req.WorldPos.DistanceSquaredTo(req.ListenerPos);
            var maxRange = MathF.Max(4f, req.MaxDistanceM);
            if (req.Priority < 85 && distSq > maxRange * maxRange * 1.15f)
            {
                DroppedCount++;
                return false;
            }

            var sameCatCount = CountActiveCategory(req.Category);
            var slotIdx = AcquireSlot(req.Priority, req.Category, distSq, sameCatCount, out var stolen);
            if (slotIdx < 0)
            {
                DroppedCount++;
                return false;
            }

            var player = _players[slotIdx];
            if (player == null || !GodotObject.IsInstanceValid(player)) return false;

            var headroomDb = ComputeCategoryHeadroomDb(req.Category, sameCatCount);
            ApplyPlayerConfig(player, req, headroomDb);

            if (!_isDummyDriver)
            {
                if (req.Stream != null)
                {
                    player.Stream = req.Stream;
                    player.Play();
                }
            }
            else
            {
                DummySuppressedPlays++;
            }

            var dur = Math.Clamp(req.DurationSec, 0.08f, 6.0f);
            _slots[slotIdx] = new VoiceSlot
            {
                Active = true,
                StartTimeSec = _clockSec,
                EndTimeSec = _clockSec + dur,
                Priority = req.Priority,
                DistanceSq = distSq,
                Category = req.Category,
                SourceEntityId = req.SourceEntityId
            };

            if (stolen) StolenCount++;
            PlayedCount++;
            RecountActiveVoices();
            return true;
        }

        private void ApplyPlayerConfig(AudioStreamPlayer3D player, in SpatialVoiceRequest req, float headroomDb)
        {
            if (player.IsInsideTree()) player.GlobalPosition = req.WorldPos;
            else player.Position = req.WorldPos;
            player.MaxDistance = req.MaxDistanceM;
            player.UnitSize = req.UnitSizeM;
            player.AttenuationModel = req.AttenuationModel;
            player.AttenuationFilterCutoffHz = Math.Clamp(req.CutoffHz, 800f, 18000f);
            player.VolumeDb = Math.Clamp(req.VolumeDb + headroomDb, -42f, 3f);
            player.PitchScale = Math.Clamp(req.PitchScale, 0.5f, 2.0f);
        }

        private int AcquireSlot(
            int priority, SpatialVoiceCategory category, float distSq, int sameCatCount, out bool stolen)
        {
            stolen = false;
            var catCap = CategoryCap(category);
            if (sameCatCount >= catCap)
            {
                var catVictim = FindWeakestSlot(filterByCategory: true, category);
                if (catVictim >= 0 && CanSteal(_slots[catVictim], priority, distSq))
                {
                    stolen = true;
                    return catVictim;
                }
                return -1;
            }

            for (var i = 0; i < MaxVoices; i++)
                if (!_slots[i].Active) return i;

            var victim = FindWeakestSlot(filterByCategory: false, category);
            if (victim >= 0 && CanSteal(_slots[victim], priority, distSq))
            {
                stolen = true;
                return victim;
            }
            return -1;
        }

        private int FindWeakestSlot(bool filterByCategory, SpatialVoiceCategory category)
        {
            var bestIdx = -1;
            var bestScore = float.MinValue;
            for (var i = 0; i < MaxVoices; i++)
            {
                if (!_slots[i].Active) continue;
                if (filterByCategory && _slots[i].Category != category) continue;
                var age = MathF.Max(0f, _clockSec - _slots[i].StartTimeSec);
                var score = (100 - _slots[i].Priority) * 100f + MathF.Min(_slots[i].DistanceSq, 4000f) * 0.25f + age * 18f;
                if (score > bestScore) { bestScore = score; bestIdx = i; }
            }
            return bestIdx;
        }

        private bool CanSteal(in VoiceSlot victim, int incomingPriority, float incomingDistSq)
        {
            if (incomingPriority > victim.Priority) return true;
            if (incomingPriority == victim.Priority && incomingDistSq < victim.DistanceSq * 0.65f) return true;
            return (victim.EndTimeSec - _clockSec) <= 0.18f;
        }

        private void ReclaimExpiredVoices()
        {
            for (var i = 0; i < MaxVoices; i++)
            {
                if (!_slots[i].Active) continue;
                var p = _players[i];
                var finishedLive = !_isDummyDriver && p != null && GodotObject.IsInstanceValid(p) && !p.Playing;
                if (_clockSec >= _slots[i].EndTimeSec || finishedLive)
                    _slots[i].Active = false;
            }
            RecountActiveVoices();
        }

        private void RecountActiveVoices()
        {
            var active = 0;
            for (var i = 0; i < MaxVoices; i++)
                if (_slots[i].Active) active++;
            ActiveVoiceCount = active;
            if (active > PeakConcurrentVoices) PeakConcurrentVoices = active;
        }

        private static int CategoryCap(SpatialVoiceCategory category) => category switch
        {
            SpatialVoiceCategory.ZombieGroan => MaxConcurrentZombieGroans,
            SpatialVoiceCategory.Footstep => MaxConcurrentFootsteps,
            _ => MaxVoices
        };

        private static float ComputeCategoryHeadroomDb(SpatialVoiceCategory category, int activeInCategory)
        {
            if (category == SpatialVoiceCategory.ZombieGroan && activeInCategory >= 2)
                return -1.4f * (activeInCategory - 1);
            if (category == SpatialVoiceCategory.Weapon && activeInCategory >= 2)
                return -1.2f * (activeInCategory - 1);
            return 0f;
        }
    }
}
