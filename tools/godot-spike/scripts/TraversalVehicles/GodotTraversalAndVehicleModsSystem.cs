// GodotTraversalAndVehicleModsSystem.cs — G51 parity lane: spatial-indexed Fence Vaulting,
// Broken-Window climbing (glass-cut risk into G44 MedicalNeeds) & Ladder climbing with G45 Athletics XP;
// plus Tier-1 Zombera.Driving vehicle hotwiring minigame (alarm -> OutbreakHeatmap & G36 Wanted),
// weld-on vehicle armor plates (pooled .SrgbToLinear() MultiMesh), driver steering/head IK poses,
// and live vehicle feel (suspension, lights/blinkers/lightbars, door swing, damage smoke/sparks, trunk loot).
using System;
using System.Collections.Generic;
using Godot;
using Zombera.Core;
using Zombera.Driving;
using Zombera.Wanted;

namespace Zombera.GodotSpike
{
    public sealed partial class GodotTraversalAndVehicleModsSystem
    {
        public const float FenceVaultBaseSec = 0.55f;
        public const float WindowClimbBaseSec = 0.85f;
        public const float LadderClimbSpeedMps = 1.8f;
        public const float CellSizeMeters = 8.0f;
        public const float MaxLinkSnapDistM = 2.6f;
        public const float ArmoredDamageCap = 0.45f;
        public const float FrontBumperRamBonus = 0.60f;
        public const float SteeringWheelRadiusM = 0.18f;

        private const int XpRingCapacity = 16;
        private const int ArmorPoolCapacity = 128;
        private const float SameLinkXpCooldownSec = 60.0f;

        private readonly Dictionary<(int cx, int cz), List<TraversalLink>> _spatialGrid = new();
        private readonly Dictionary<long, TraversalLink> _linksById = new();
        private readonly Dictionary<string, ActiveTraversalState> _activeTraversals = new();
        private readonly Dictionary<string, VehicleHotwireState> _vehicles = new(StringComparer.Ordinal);
        private readonly List<string> _finishedTraversals = new(4);
        private readonly DrivingTuning _drivingTuning = new();
        private readonly SystemRandomSource _rng = new(51051);
        private readonly long[] _xpRingKeys = new long[XpRingCapacity];
        private readonly float[] _xpRingTimes = new float[XpRingCapacity];

        private ZomberaMain _host;
        private Node3D _root;
        private MultiMesh _armorMm;
        private int _xpRingNext;
        private int _xpRingCount;
        private float _simClockSec;
        private long _nextLinkId = 1;
        private bool _armorDirty;

        public int LinkCount => _linksById.Count;
        public int VehicleCount => _vehicles.Count;
        public int ActiveTraversalCount => _activeTraversals.Count;
        public int VisibleArmorPlates => _armorMm?.VisibleInstanceCount ?? 0;

        public void Initialize(ZomberaMain host, Vector2 cityCenter)
        {
            _host = host;
            if (host != null && _root == null)
            {
                _root = new Node3D { Name = "G51TraversalVehicles" };
                host.AddChild(_root);
                _armorMm = BuildArmorMultiMeshPool();
                InitializeTraversalAndHotwireVisuals();
                InitializeVehicleFeelVisuals();
            }

            SeedDefaultLinksAndVehicles(cityCenter);
        }

        public void Dispose()
        {
            _spatialGrid.Clear();
            _linksById.Clear();
            _activeTraversals.Clear();
            _vehicles.Clear();
            _finishedTraversals.Clear();
            _xpRingCount = 0;
            _xpRingNext = 0;
            DisposeVehicleFeelVisuals();
            DisposeTraversalAndHotwireVisuals();
            if (_root != null && GodotObject.IsInstanceValid(_root)) _root.QueueFree();
            _root = null;
            _armorMm = null;
            _host = null;
        }

        private float SampleWalkableGroundY(float x, float z)
        {
            var terrain = _host?.WorldScene?.Terrain;
            var surface = (_host?.Subsystems?.ActorSystem as GodotRealActorSystem)?.WalkableSurface;
            if (surface != null) return surface.SampleGroundY(terrain, x, z);
            return terrain != null ? terrain.Sample(x, z) : 0f;
        }

        private MultiMesh BuildArmorMultiMeshPool()
        {
            var mm = new MultiMesh
            {
                TransformFormat = MultiMesh.TransformFormatEnum.Transform3D,
                UseColors = true,
                InstanceCount = ArmorPoolCapacity,
                VisibleInstanceCount = 0,
                Mesh = new BoxMesh { Size = Vector3.One }
            };
            var mat = new StandardMaterial3D { VertexColorUseAsAlbedo = true, Roughness = 0.72f, Metallic = 0.55f };
            _root.AddChild(new MultiMeshInstance3D
            {
                Name = "WeldArmorPlates",
                Multimesh = mm,
                MaterialOverride = mat,
                CastShadow = GeometryInstance3D.ShadowCastingSetting.Off
            });
            return mm;
        }

        private void SeedDefaultLinksAndVehicles(Vector2 center)
        {
            float cx = center.X;
            float cz = center.Y;
            RegisterFenceVault(new Vector3(cx + 6f, SampleWalkableGroundY(cx + 6f, cz + 2f), cz + 2f), new Vector3(cx + 8.2f, SampleWalkableGroundY(cx + 8.2f, cz + 2f), cz + 2f), 1.15f);
            RegisterBrokenWindow(new Vector3(cx + 12f, SampleWalkableGroundY(cx + 12f, cz + 4f), cz + 4f), new Vector3(cx + 13.8f, SampleWalkableGroundY(cx + 13.8f, cz + 4f), cz + 4f), hasGlassRisk: true);
            RegisterLadder(new Vector3(cx + 15f, SampleWalkableGroundY(cx + 15f, cz + 6f), cz + 6f), heightM: 3.6f);

            RegisterVehicle("veh_sedan_01", new Vector3(cx + 4f, SampleWalkableGroundY(cx + 4f, cz - 8f), cz - 8f), isLocked: true, hasKey: false, yawRad: 0f, engineHealthPct: 100f, hasTrunkLoot: true);
            RegisterVehicle("veh_pickup_02", new Vector3(cx - 8f, SampleWalkableGroundY(cx - 8f, cz - 6f), cz - 6f), isLocked: false, hasKey: true, yawRad: 0.35f, engineHealthPct: 52f, hasTrunkLoot: true);
            RegisterVehicle("veh_police_03", new Vector3(cx + 14f, SampleWalkableGroundY(cx + 14f, cz - 12f), cz - 12f), isLocked: false, hasKey: true, yawRad: -0.22f, engineHealthPct: 92f, hasTrunkLoot: true, emergencyKind: EmergencyServiceKind.Police);
            SetVehicleSiren("veh_police_03", true);

            var seedScrap = 10;
            WeldArmorPlate("veh_pickup_02", VehicleArmorSlot.FrontRamBumper, ref seedScrap, 35);
            WeldArmorPlate("veh_pickup_02", VehicleArmorSlot.DoorPlates, ref seedScrap, 35);
            _linkVisualsDirty = true;
        }

        public TraversalLink RegisterFenceVault(Vector3 sideA, Vector3 sideB, float heightM = 1.15f)
        {
            return RegisterLink(new TraversalLink
            {
                LinkId = _nextLinkId++,
                Kind = TraversalLinkKind.FenceVault,
                Start = sideA,
                End = sideB,
                HeightM = heightM,
                StaminaCost = 10f,
                SpeedMultiplier = 1.0f,
                AthleticsXpYield = 3.0f
            });
        }

        public TraversalLink RegisterBrokenWindow(Vector3 outsidePos, Vector3 insidePos, bool hasGlassRisk = true)
        {
            return RegisterLink(new TraversalLink
            {
                LinkId = _nextLinkId++,
                Kind = TraversalLinkKind.BrokenWindowClimb,
                Start = outsidePos,
                End = insidePos,
                HeightM = 1.05f,
                StaminaCost = 8f,
                SpeedMultiplier = 1.0f,
                HasGlassShardRisk = hasGlassRisk,
                AthleticsXpYield = 2.0f
            });
        }

        public TraversalLink RegisterLadder(Vector3 basePos, float heightM = 3.6f)
        {
            float clampedH = Mathf.Max(1.2f, heightM);
            return RegisterLink(new TraversalLink
            {
                LinkId = _nextLinkId++,
                Kind = TraversalLinkKind.LadderClimb,
                Start = basePos,
                End = basePos + new Vector3(0f, clampedH, 0f),
                HeightM = clampedH,
                StaminaCost = 6f + clampedH * 1.2f,
                SpeedMultiplier = 1.0f,
                AthleticsXpYield = 2.5f
            });
        }

        public TraversalLink RegisterLink(TraversalLink link)
        {
            if (link == null) return null;
            if (link.LinkId <= 0) link.LinkId = _nextLinkId++;
            _linksById[link.LinkId] = link;
            AddToSpatialCell(link.Start, link);
            AddToSpatialCell(link.End, link);
            _linkVisualsDirty = true;
            return link;
        }

        public bool ClearWindowGlass(long linkId)
        {
            if (!_linksById.TryGetValue(linkId, out var link) || link.Kind != TraversalLinkKind.BrokenWindowClimb)
                return false;
            link.HasGlassShardRisk = false;
            return true;
        }

        private void AddToSpatialCell(Vector3 pos, TraversalLink link)
        {
            var key = CellKey(pos);
            if (!_spatialGrid.TryGetValue(key, out var bucket))
            {
                bucket = new List<TraversalLink>(4);
                _spatialGrid[key] = bucket;
            }
            if (!bucket.Contains(link)) bucket.Add(link);
        }

        private static (int cx, int cz) CellKey(Vector3 p) =>
            (Mathf.FloorToInt(p.X / CellSizeMeters), Mathf.FloorToInt(p.Z / CellSizeMeters));

        public TraversalLink FindNearestLink(Vector3 pos, Vector3 forward, float maxDistM = MaxLinkSnapDistM)
        {
            var center = CellKey(pos);
            float bestDistSq = maxDistM * maxDistM;
            TraversalLink best = null;

            for (int dx = -1; dx <= 1; dx++)
            {
                for (int dz = -1; dz <= 1; dz++)
                {
                    if (!_spatialGrid.TryGetValue((center.cx + dx, center.cz + dz), out var bucket)) continue;
                    EvaluateBucket(bucket, pos, forward, ref bestDistSq, ref best);
                }
            }
            return best;
        }

        private static void EvaluateBucket(
            List<TraversalLink> bucket, Vector3 pos, Vector3 forward, ref float bestDistSq, ref TraversalLink best)
        {
            for (int i = 0; i < bucket.Count; i++)
            {
                var link = bucket[i];
                float dStart = pos.DistanceSquaredTo(link.Start);
                float dEnd = pos.DistanceSquaredTo(link.End);
                float distSq = Mathf.Min(dStart, dEnd);
                if (distSq > bestDistSq) continue;

                if (link.Kind != TraversalLinkKind.LadderClimb && forward.LengthSquared() > 0.01f)
                {
                    Vector3 across = dStart <= dEnd ? (link.End - link.Start) : (link.Start - link.End);
                    across.Y = 0f;
                    if (across.LengthSquared() > 0.01f && across.Normalized().Dot(forward.Normalized()) < -0.25f)
                        continue;
                }

                bestDistSq = distSq;
                best = link;
            }
        }

        public bool TryStartTraversal(
            string unitId,
            Vector3 pos,
            Vector3 forward,
            float staminaAvailable,
            out ActiveTraversalState state,
            out float staminaSpent,
            out float xpAwarded,
            out bool glassCut,
            int agilityLevel = 20,
            bool forceGlassCutCheck = false)
        {
            state = null;
            staminaSpent = 0f;
            xpAwarded = 0f;
            glassCut = false;
            if (string.IsNullOrEmpty(unitId) || _activeTraversals.ContainsKey(unitId)) return false;

            var link = FindNearestLink(pos, forward);
            if (link == null) return false;

            bool fromStart = pos.DistanceSquaredTo(link.Start) <= pos.DistanceSquaredTo(link.End);
            Vector3 fromPos = fromStart ? link.Start : link.End;
            Vector3 toPos = fromStart ? link.End : link.Start;

            float agilityScale = Mathf.Lerp(1.15f, 0.80f, Mathf.Clamp((agilityLevel - 1) / 99f, 0f, 1f));
            float duration = ComputeTraversalDuration(link, fromPos, toPos, agilityScale);
            staminaSpent = Mathf.Min(staminaAvailable, link.StaminaCost);
            if (staminaAvailable < link.StaminaCost) duration *= 1.25f;

            if (link.Kind == TraversalLinkKind.BrokenWindowClimb && link.HasGlassShardRisk)
            {
                glassCut = forceGlassCutCheck || _rng.NextFloat01() < 0.45f;
                if (glassCut) _host?.MedicalNeeds?.ApplyZoneInjury(MedicalZone.LeftArm, MedicalCondition.Bleeding, 12f);
            }

            if (TryAwardTraversalXp(link.LinkId, link.AthleticsXpYield, out xpAwarded))
                _host?.SquadJobs?.AwardSkillXp(unitId, SquadSkill.Athletics, xpAwarded);

            state = new ActiveTraversalState
            {
                UnitId = unitId,
                Link = link,
                FromPos = fromPos,
                ToPos = toPos,
                CurrentPos = fromPos,
                DurationSec = duration,
                GlassCutOccurred = glassCut
            };
            _activeTraversals[unitId] = state;
            return true;
        }

        private static float ComputeTraversalDuration(TraversalLink link, Vector3 fromPos, Vector3 toPos, float agilityScale)
        {
            float speed = Mathf.Max(0.25f, link.SpeedMultiplier);
            return link.Kind switch
            {
                TraversalLinkKind.FenceVault => FenceVaultBaseSec * agilityScale / speed,
                TraversalLinkKind.BrokenWindowClimb => WindowClimbBaseSec * agilityScale / speed,
                TraversalLinkKind.LadderClimb => Mathf.Max(0.35f, Mathf.Abs(toPos.Y - fromPos.Y) / (LadderClimbSpeedMps * speed)),
                _ => FenceVaultBaseSec
            };
        }

        private bool TryAwardTraversalXp(long linkId, float yieldXp, out float awarded)
        {
            awarded = 0f;
            for (int i = 0; i < _xpRingCount; i++)
            {
                if (_xpRingKeys[i] == linkId && (_simClockSec - _xpRingTimes[i]) < SameLinkXpCooldownSec)
                    return false;
            }

            awarded = yieldXp;
            _xpRingKeys[_xpRingNext] = linkId;
            _xpRingTimes[_xpRingNext] = _simClockSec;
            _xpRingNext = (_xpRingNext + 1) % XpRingCapacity;
            if (_xpRingCount < XpRingCapacity) _xpRingCount++;
            return true;
        }

        public bool TryHandleSpaceVaultOrClimb(Vector3 playerPos, Vector3 forward) =>
            TryStartTraversal("player", playerPos, forward, 100f, out _, out _, out _, out _);

        public void Tick(float dt, Vector3 actorPos, bool actorDamaged = false)
        {
            float clampedDt = Mathf.Max(0f, dt);
            _simClockSec += clampedDt;
            TickTraversals(clampedDt);
            TickHotwires(clampedDt, actorPos, actorDamaged);
            TickVehicleFeelAndVisuals(clampedDt, actorPos);
            SyncLiveTraversalAndHotwireVisuals(clampedDt);
            if (_armorDirty && _armorMm != null) RebuildArmorMultiMesh();
        }

        private void TickTraversals(float dt)
        {
            if (_activeTraversals.Count == 0) return;
            _finishedTraversals.Clear();
            foreach (var kv in _activeTraversals)
            {
                var st = kv.Value;
                st.ElapsedSec = Mathf.Min(st.DurationSec, st.ElapsedSec + dt);
                st.CurrentPos = EvaluateTraversalPosition(st);
                if (st.Completed) _finishedTraversals.Add(kv.Key);
            }
            for (int i = 0; i < _finishedTraversals.Count; i++)
                _activeTraversals.Remove(_finishedTraversals[i]);
        }

        private static Vector3 EvaluateTraversalPosition(ActiveTraversalState st) =>
            EvaluateTraversalPositionAt(st, st.Progress01);

        private static Vector3 EvaluateTraversalPositionAt(ActiveTraversalState st, float rawT)
        {
            float t = Mathf.Clamp(rawT, 0f, 1f);
            if (st.Link.Kind == TraversalLinkKind.LadderClimb)
            {
                var pLad = st.FromPos.Lerp(st.ToPos, t);
                float rungSway = Mathf.Sin(t * Mathf.Max(2f, st.Link.HeightM * 2.5f) * Mathf.Pi) * 0.04f * Mathf.Sin(t * Mathf.Pi);
                pLad.X += rungSway;
                return pLad;
            }

            float smoothT = t * t * (3f - 2f * t);
            Vector3 p = st.FromPos.Lerp(st.ToPos, smoothT);
            if (st.Link.Kind == TraversalLinkKind.BrokenWindowClimb)
            {
                float sillH = st.Link.HeightM * 0.68f;
                float envelope = t < 0.30f ? (t / 0.30f) : (t > 0.72f ? (1f - t) / 0.28f : 1f);
                p.Y += Mathf.Clamp(envelope, 0f, 1f) * sillH;
                return p;
            }

            float arcH = st.Link.HeightM * 0.72f + 0.36f;
            p.Y += Mathf.Sin(t * Mathf.Pi) * arcH;
            return p;
        }
    }
}
