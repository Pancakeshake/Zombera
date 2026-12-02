// GodotTurningCorpseAnimator.cs — G50/L13 animated Turning corpse reanimation visuals:
// Dormant -> Twitching convulsions -> 1.35s smooth push-up Rise transition with progressive necrotic
// skin shift, arterial blood pooling, and Zombie.Rise groan trigger -> Risen zombie handoff.
// Zero-idle-cost MultiMesh (CastShadow=Off, .SrgbToLinear()).

using System;
using System.Collections.Generic;
using Godot;
using Zombera.Sim;

namespace Zombera.GodotSpike.ZombieTurning
{
    public sealed class GodotTurningCorpseAnimator
    {
        public const int MaxTurningCorpses = 16;
        public const float RiseDurationSec = 1.35f;
        private const int PartsPerCorpse = 6;

        private struct TurningSlot
        {
            public bool Active;
            public ReanimationRecord Record;
            public Vector3 Position;
            public float YawRad;
            public double StartSec;
            public double DueSec;
            public double ElapsedSec;
            public TurningPhase Phase;
            public float TwitchAmplitude;
            public float RiseProgress01;
            public float InfectedProgress;
            public float BloodAmount;
            public bool GroanTriggered;
            public Color AliveSkin;
            public Color NecroticSkin;
            public Color OutfitColor;
        }

        private static readonly Aabb WorldBoundsAabb = new(new Vector3(-20000f, -500f, -20000f), new Vector3(40000f, 3000f, 40000f));
        private static readonly Color BloodStainColor = new(0.28f, 0.024f, 0.028f);
        private static readonly Vector3[] StandingOffsets =
        {
            new(0f, 0.90f, 0f), new(0f, 1.26f, 0f), new(0f, 1.62f, 0f),
            new(-0.27f, 1.22f, 0f), new(0.27f, 1.22f, 0f), new(0f, 0.45f, 0f)
        };
        private static readonly Vector3[] ProneOffsets =
        {
            new(0f, 0.14f, 0f), new(0f, 0.16f, 0.36f), new(0f, 0.17f, 0.72f),
            new(-0.28f, 0.13f, 0.32f), new(0.28f, 0.13f, 0.32f), new(0f, 0.14f, -0.44f)
        };
        private static readonly Vector3[] PartSizes =
        {
            new(0.32f, 0.22f, 0.22f), new(0.36f, 0.44f, 0.22f), new(0.22f, 0.24f, 0.22f),
            new(0.13f, 0.52f, 0.13f), new(0.13f, 0.52f, 0.13f), new(0.30f, 0.68f, 0.18f)
        };

        private readonly TurningSlot[] _slots = new TurningSlot[MaxTurningCorpses];
        private readonly List<ReanimationRecord> _risenQueue = new(8);
        private MultiMesh _corpseMm;
        private Node3D _root;
        private Func<float, float, float> _sampleGroundY;
        private int _cursor;
        private bool _dirty;

        public event Action<string, Vector3, string> OnCorpseGroanTriggered;

        public int ActiveCount { get; private set; }
        public int GroanTriggersTotal { get; private set; }
        public int CompletedRisesTotal { get; private set; }

        public void AttachRenderer(Node3D host, Func<float, float, float> sampleGroundY)
        {
            _sampleGroundY = sampleGroundY;
            if (host == null || _root != null) return;
            _root = new Node3D { Name = "ZomberaTurningCorpses" };
            host.AddChild(_root);

            _corpseMm = new MultiMesh
            {
                TransformFormat = MultiMesh.TransformFormatEnum.Transform3D,
                UseColors = true,
                InstanceCount = MaxTurningCorpses * PartsPerCorpse,
                VisibleInstanceCount = 0,
                Mesh = new BoxMesh { Size = Vector3.One }
            };
            RenderingServer.MultimeshSetCustomAabb(_corpseMm.GetRid(), WorldBoundsAabb);
            _root.AddChild(new MultiMeshInstance3D
            {
                Name = "TurningCorpsesMM",
                Multimesh = _corpseMm,
                CustomAabb = WorldBoundsAabb,
                ExtraCullMargin = 16384f,
                IgnoreOcclusionCulling = true,
                CastShadow = GeometryInstance3D.ShadowCastingSetting.Off,
                MaterialOverride = new StandardMaterial3D { VertexColorUseAsAlbedo = true, Roughness = 0.72f, Metallic = 0.03f }
            });
        }

        public void BeginCorpse(
            ReanimationRecord record, SimVec3 pos, float yawRad, double startSec, double dueSec,
            Color? outfitTint = null, Color? necroticTint = null, float initialBlood = 0.36f)
        {
            var idx = FindSlotIndex(record.UnitId);
            var gy = _sampleGroundY != null ? _sampleGroundY(pos.x, pos.z) : pos.y;
            _slots[idx] = new TurningSlot
            {
                Active = true,
                Record = record,
                Position = new Vector3(pos.x, gy, pos.z),
                YawRad = yawRad,
                StartSec = startSec,
                DueSec = Math.Max(startSec + 0.5, dueSec),
                ElapsedSec = 0.0,
                Phase = TurningPhase.Dormant,
                TwitchAmplitude = 0f,
                RiseProgress01 = 0f,
                InfectedProgress = 0.25f,
                BloodAmount = Math.Clamp(initialBlood, 0f, 1f),
                GroanTriggered = false,
                AliveSkin = new Color(0.66f, 0.52f, 0.44f),
                NecroticSkin = necroticTint ?? new Color(0.42f, 0.49f, 0.39f),
                OutfitColor = outfitTint ?? new Color(0.28f, 0.30f, 0.27f)
            };
            _dirty = true;
            RecountActive();
        }

        public void Step(float dt, List<ReanimationRecord> newlyRisenOut = null)
        {
            if (dt <= 0f) return;
            var anyActive = false;
            for (var i = 0; i < _slots.Length; i++)
            {
                if (!_slots[i].Active) continue;
                anyActive = true;
                AdvanceSlot(ref _slots[i], dt, newlyRisenOut);
            }
            if (anyActive || _dirty)
            {
                UploadMultiMesh();
                _dirty = false;
            }
            RecountActive();
        }

        public bool TryGetSnapshot(string unitId, out TurningCorpseSnapshot snap)
        {
            for (var i = 0; i < _slots.Length; i++)
            {
                if (!_slots[i].Active || _slots[i].Record.UnitId != unitId) continue;
                var s = _slots[i];
                snap = new TurningCorpseSnapshot(
                    s.Record.UnitId, s.Phase, s.TwitchAmplitude, s.RiseProgress01,
                    s.InfectedProgress, s.GroanTriggered,
                    s.GroanTriggered ? GodotZombieTurningModels.RiseAudioKey : "",
                    s.BloodAmount);
                return true;
            }
            snap = default;
            return false;
        }

        public void Clear()
        {
            Array.Clear(_slots, 0, _slots.Length);
            _risenQueue.Clear();
            ActiveCount = 0;
            _dirty = false;
            if (_corpseMm != null) _corpseMm.VisibleInstanceCount = 0;
        }

        public void Dispose()
        {
            Clear();
            if (_root != null && GodotObject.IsInstanceValid(_root)) _root.QueueFree();
            _root = null; _corpseMm = null;
        }

        private void AdvanceSlot(ref TurningSlot s, float dt, List<ReanimationRecord> newlyRisenOut)
        {
            s.ElapsedSec += dt;
            var delay = Math.Max(0.5, s.DueSec - s.StartSec);
            var norm = (float)Math.Clamp(s.ElapsedSec / delay, 0.0, 2.5);

            if (norm < 0.55f)
            {
                var p = norm / 0.55f;
                s.Phase = TurningPhase.Dormant;
                s.TwitchAmplitude = 0f;
                s.RiseProgress01 = 0f;
                s.InfectedProgress = Mathf.Lerp(0.25f, 0.55f, p);
                s.BloodAmount = Mathf.Lerp(0.36f, 0.54f, p);
                return;
            }

            if (norm < 0.90f)
            {
                var tw = (norm - 0.55f) / 0.35f;
                s.Phase = TurningPhase.Twitching;
                s.TwitchAmplitude = Math.Clamp(0.08f + tw * 0.92f, 0f, 1f);
                s.RiseProgress01 = 0f;
                s.InfectedProgress = Mathf.Lerp(0.55f, 0.86f, tw);
                s.BloodAmount = Mathf.Lerp(0.54f, 0.72f, tw);
                return;
            }

            if (!s.GroanTriggered)
            {
                s.GroanTriggered = true;
                GroanTriggersTotal++;
                OnCorpseGroanTriggered?.Invoke(s.Record.UnitId, s.Position, GodotZombieTurningModels.RiseAudioKey);
            }

            s.Phase = TurningPhase.Rising;
            var riseElapsed = (float)Math.Max(0.0, s.ElapsedSec - delay * 0.90);
            var raw = Math.Clamp(riseElapsed / RiseDurationSec, 0f, 1f);
            s.RiseProgress01 = raw * raw * (3f - 2f * raw);
            s.TwitchAmplitude = (1f - s.RiseProgress01) * 0.45f;
            s.InfectedProgress = Mathf.Lerp(0.86f, 1.0f, s.RiseProgress01);
            s.BloodAmount = Mathf.Lerp(0.72f, 0.86f, s.RiseProgress01);

            if (raw >= 1f)
            {
                s.Phase = TurningPhase.Risen;
                s.Active = false;
                CompletedRisesTotal++;
                _risenQueue.Add(s.Record);
                newlyRisenOut?.Add(s.Record);
            }
        }

        private void UploadMultiMesh()
        {
            if (_corpseMm == null) return;
            var n = 0;
            for (var i = 0; i < _slots.Length; i++)
            {
                if (!_slots[i].Active) continue;
                var s = _slots[i];
                var yawRot = Basis.FromEuler(new Vector3(0f, s.YawRad, 0f));
                var skin = s.AliveSkin.Lerp(s.NecroticSkin, s.InfectedProgress).Lerp(BloodStainColor, s.BloodAmount * 0.22f);
                var outfit = s.OutfitColor.Lerp(BloodStainColor, s.BloodAmount * 0.42f);
                var pitch = Mathf.Lerp(Mathf.Pi * 0.5f, 0.14f, s.RiseProgress01);

                for (var p = 0; p < PartsPerCorpse; p++)
                {
                    var tremor = ComputeTremor(s, p);
                    var localOff = ProneOffsets[p].Lerp(StandingOffsets[p], s.RiseProgress01) + tremor;
                    var worldPos = s.Position + yawRot * localOff;
                    var limbRoll = (p == 3 ? 0.22f : (p == 4 ? -0.22f : 0f)) * (1f - s.RiseProgress01) + tremor.X * 1.8f;
                    var basis = Basis.FromEuler(new Vector3(pitch, s.YawRad, limbRoll)) * Basis.FromScale(PartSizes[p]);
                    var col = p == 2 ? skin : (p == 5 ? outfit * 0.72f : outfit);
                    _corpseMm.SetInstanceTransform(n, new Transform3D(basis, worldPos));
                    _corpseMm.SetInstanceColor(n, col.SrgbToLinear());
                    n++;
                }
            }
            _corpseMm.VisibleInstanceCount = n;
        }

        private static Vector3 ComputeTremor(in TurningSlot s, int partIdx)
        {
            if (s.TwitchAmplitude <= 0.001f) return Vector3.Zero;
            var t = (float)s.ElapsedSec;
            var amp = s.TwitchAmplitude * (partIdx == 2 || partIdx == 3 || partIdx == 4 ? 0.055f : 0.025f);
            var sx = MathF.Sin(t * (26f + partIdx * 5.3f)) * amp;
            var sy = MathF.Abs(MathF.Cos(t * (19f + partIdx * 3.7f))) * amp * 0.7f;
            return new Vector3(sx, sy, 0f);
        }

        private int FindSlotIndex(string unitId)
        {
            for (var i = 0; i < _slots.Length; i++)
                if (_slots[i].Active && _slots[i].Record.UnitId == unitId) return i;
            for (var i = 0; i < _slots.Length; i++)
                if (!_slots[i].Active) return i;
            return _cursor++ % MaxTurningCorpses;
        }

        private void RecountActive()
        {
            var c = 0;
            for (var i = 0; i < _slots.Length; i++) if (_slots[i].Active) c++;
            ActiveCount = c;
        }
    }
}
