// GodotCombatFeedback3D.cs — Pooled 3D billboard floating combat/medical/order feedback
// (24 reusable Label3D slots, FixedSize, crisp outline, ease-out rise & alpha fade,
// zero runtime allocations after init, idle/invisible during HideHud / Gate 3 captures).

using System;
using Godot;

namespace Zombera.GodotSpike
{
    public enum CombatFeedbackKind
    {
        Damage,
        Crit,
        BlockOrDodge,
        Heal,
        LootOrCraft,
        Order
    }

    public readonly struct CombatFeedbackSelfTestReport
    {
        public readonly bool Ok;
        public readonly int PoolSize;
        public readonly int PopupsSpawned;
        public readonly int FormationRings;
        public readonly int PreviewPips;

        public CombatFeedbackSelfTestReport(bool ok, int poolSize, int popupsSpawned, int formationRings, int previewPips)
        {
            Ok = ok;
            PoolSize = poolSize;
            PopupsSpawned = popupsSpawned;
            FormationRings = formationRings;
            PreviewPips = previewPips;
        }

        public string FormatSmokeLine() =>
            $"[CombatFeedback] SelfTest={(Ok ? "PASS" : "FAIL")} PoolSize={PoolSize} " +
            $"PopupsSpawned={PopupsSpawned} FormationRings={FormationRings} PreviewPips={PreviewPips}";
    }

    public sealed class GodotCombatFeedback3D
    {
        public const int MaxPoolSize = 24;

        private const float DefaultDurationSec = 2.6f;
        private const float DefaultRiseM = 0.55f;
        private const float BasePixelSize = 0.00072f;

        private static readonly Color ColorDamage = new(1.00f, 0.30f, 0.28f, 1f);
        private static readonly Color ColorCrit = new(1.00f, 0.78f, 0.18f, 1f);
        private static readonly Color ColorBlock = new(0.76f, 0.86f, 0.95f, 1f);
        private static readonly Color ColorHeal = new(0.24f, 0.95f, 0.56f, 1f);
        private static readonly Color ColorLoot = new(0.38f, 0.88f, 1.00f, 1f);
        private static readonly Color ColorOrder = new(1.00f, 0.84f, 0.40f, 1f);
        private static readonly Color OutlineBase = new(0.04f, 0.04f, 0.06f, 1f);

        private struct PopupSlot
        {
            public Label3D Label;
            public Vector3 StartPos;
            public Vector3 DriftOffset;
            public Color BaseColor;
            public float BaseScale;
            public float RiseM;
            public float Elapsed;
            public float Duration;
            public bool Active;
        }

        private readonly PopupSlot[] _slots = new PopupSlot[MaxPoolSize];
        private const int TracerPoolSize = 8;
        private struct TracerSlot { public MeshInstance3D Beam, Puff; public StandardMaterial3D BeamMat, PuffMat; public Color BeamCol, PuffCol; public Vector3 ImpactPos; public float Elapsed, Duration; public bool Active; }
        private readonly TracerSlot[] _tracers = new TracerSlot[TracerPoolSize];
        private MeshInstance3D _muzzleFlash;
        private StandardMaterial3D _muzzleMat;
        private float _muzzleElapsed;
        private int _tracerCursor, _activeVfxCount;
        private Node3D _root;
        private int _cursor;
        private int _totalSpawned;
        private int _activeCount;
        private bool _hidden;

        public int PoolSize => _root == null ? 0 : MaxPoolSize;
        public int TotalPopupsSpawned => _totalSpawned;
        public int ActivePopupCount => _activeCount;

        public void Initialize(Node3D parent, bool initiallyHidden = false)
        {
            if (parent == null || _root != null) return;
            _hidden = initiallyHidden;
            _root = new Node3D { Name = "GodotCombatFeedback3D", Visible = !_hidden };
            _root.TreeExiting += Shutdown;
            parent.AddChild(_root);
            InitShotVfxPool();

            for (var i = 0; i < MaxPoolSize; i++)
            {
                var lbl = new Label3D
                {
                    Name = $"CombatPopup_{i:D2}",
                    Billboard = BaseMaterial3D.BillboardModeEnum.Enabled,
                    FixedSize = true,
                    PixelSize = BasePixelSize,
                    FontSize = 36,
                    OutlineSize = 11,
                    Modulate = Colors.White,
                    OutlineModulate = OutlineBase,
                    NoDepthTest = true,
                    RenderPriority = 12,
                    OutlineRenderPriority = 11,
                    Shaded = false,
                    DoubleSided = true,
                    HorizontalAlignment = HorizontalAlignment.Center,
                    VerticalAlignment = VerticalAlignment.Center,
                    Visible = false
                };
                _root.AddChild(lbl);
                _slots[i] = new PopupSlot { Label = lbl };
            }
        }

        public void SetHidden(bool hidden)
        {
            _hidden = hidden;
            if (_root != null && GodotObject.IsInstanceValid(_root))
                _root.Visible = !_hidden;
        }

        public void Shutdown()
        {
            ClearAll();
        }

        public void ClearAll()
        {
            for (var i = 0; i < MaxPoolSize; i++)
            {
                _slots[i].Active = false;
                _slots[i].Elapsed = 0f;
                var lbl = _slots[i].Label;
                if (lbl != null && GodotObject.IsInstanceValid(lbl))
                    lbl.Visible = false;
            }
            _activeCount = 0;
            for (var i = 0; i < TracerPoolSize; i++)
            {
                _tracers[i].Active = false;
                if (_tracers[i].Beam != null && GodotObject.IsInstanceValid(_tracers[i].Beam)) _tracers[i].Beam.Visible = false;
                if (_tracers[i].Puff != null && GodotObject.IsInstanceValid(_tracers[i].Puff)) _tracers[i].Puff.Visible = false;
            }
            if (_muzzleFlash != null && GodotObject.IsInstanceValid(_muzzleFlash)) _muzzleFlash.Visible = false;
            _muzzleElapsed = 0f; _activeVfxCount = 0;
        }

        public bool Spawn(
            string text,
            Vector3 worldPos,
            CombatFeedbackKind kind,
            float durationSec = DefaultDurationSec,
            Vector3? lateralSpread = null)
        {
            if (_root == null || string.IsNullOrWhiteSpace(text)) return false;

            var idx = _cursor;
            _cursor = (_cursor + 1) % MaxPoolSize;
            ref var slot = ref _slots[idx];
            if (slot.Label == null || !GodotObject.IsInstanceValid(slot.Label)) return false;

            if (!slot.Active) _activeCount++;
            var color = ResolveKindColor(kind);
            var scale = kind == CombatFeedbackKind.Crit ? 1.18f : (kind == CombatFeedbackKind.Order ? 1.06f : 1.00f);
            var spread = lateralSpread ?? ComputeAutoSpread(idx);
            var placedPos = ResolveNonOverlappingPos(worldPos, idx);

            slot.StartPos = placedPos;
            slot.DriftOffset = spread;
            slot.BaseColor = color;
            slot.BaseScale = scale;
            slot.RiseM = kind == CombatFeedbackKind.Crit ? DefaultRiseM * 1.18f : DefaultRiseM;
            slot.Elapsed = 0f;
            slot.Duration = Math.Clamp(durationSec, 0.5f, 0.70f);
            slot.Active = true;

            slot.Label.Text = text;
            slot.Label.GlobalPosition = placedPos + spread * 0.25f;
            slot.Label.Scale = Vector3.One * (scale * 0.72f);
            slot.Label.Modulate = color;
            slot.Label.OutlineModulate = OutlineBase;
            slot.Label.Visible = !_hidden;

            _totalSpawned++;
            return true;
        }

        public void SpawnDamage(Vector3 worldPos, int amount, bool isCrit) =>
            Spawn(isCrit ? $"CRIT -{Math.Max(1, amount)}!" : $"-{Math.Max(1, amount)}", worldPos, isCrit ? CombatFeedbackKind.Crit : CombatFeedbackKind.Damage);

        public void SpawnDefense(Vector3 worldPos, bool blocked) => Spawn(blocked ? "BLOCKED" : "DODGE", worldPos, CombatFeedbackKind.BlockOrDodge, 2.0f);
        public void SpawnHeal(Vector3 worldPos, string text) => Spawn(text, worldPos, CombatFeedbackKind.Heal, 2.8f);
        public void SpawnLootOrCraft(Vector3 worldPos, string text) => Spawn(text, worldPos, CombatFeedbackKind.LootOrCraft, 2.4f);
        public void SpawnOrder(Vector3 worldPos, string text) => Spawn(text, worldPos, CombatFeedbackKind.Order, 2.8f);

        public void SpawnBulletTracer(Vector3 muzzlePos, Vector3 impactPos, bool hitTarget = false)
        {
            if (_root == null) return;
            var diff = impactPos - muzzlePos;
            var len = MathF.Max(0.18f, diff.Length());
            var dir = diff.LengthSquared() > 1e-5f ? diff.Normalized() : Vector3.Forward;
            var up = MathF.Abs(dir.Y) > 0.95f ? Vector3.Right : Vector3.Up;
            var right = up.Cross(dir).Normalized();
            var orthoUp = dir.Cross(right).Normalized();

            if (_muzzleFlash != null && GodotObject.IsInstanceValid(_muzzleFlash))
            {
                _muzzleFlash.GlobalPosition = muzzlePos;
                _muzzleFlash.Scale = Vector3.One * 0.22f;
                _muzzleFlash.Visible = !_hidden;
                _muzzleElapsed = 0.06f;
            }
            var idx = _tracerCursor; _tracerCursor = (_tracerCursor + 1) % TracerPoolSize;
            ref var slot = ref _tracers[idx];
            if (slot.Beam == null || !GodotObject.IsInstanceValid(slot.Beam)) return;
            if (!slot.Active) _activeVfxCount++;
            slot.Active = true; slot.Elapsed = 0f; slot.Duration = 0.16f;
            slot.ImpactPos = impactPos;
            slot.BeamCol = new Color(1.00f, 0.90f, 0.36f, 0.96f);
            slot.PuffCol = hitTarget ? new Color(0.95f, 0.26f, 0.20f, 0.90f) : new Color(0.76f, 0.68f, 0.54f, 0.85f);
            slot.BeamMat.AlbedoColor = slot.BeamCol;
            slot.Beam.Transform = new Transform3D(new Basis(right * 0.042f, orthoUp * 0.042f, dir * len), (muzzlePos + impactPos) * 0.5f);
            slot.Beam.Visible = !_hidden;
            ApplyImpactPuffSlot(ref slot, impactPos, slot.PuffCol);
        }

        public void SpawnImpactPuff(Vector3 impactPos, bool isHitTarget = false)
        {
            if (_root == null) return;
            var idx = _tracerCursor; _tracerCursor = (_tracerCursor + 1) % TracerPoolSize;
            ref var slot = ref _tracers[idx];
            if (slot.Puff == null || !GodotObject.IsInstanceValid(slot.Puff)) return;
            if (!slot.Active) _activeVfxCount++;
            slot.Active = true; slot.Elapsed = 0f; slot.Duration = 0.22f;
            slot.ImpactPos = impactPos;
            slot.PuffCol = isHitTarget ? new Color(0.95f, 0.28f, 0.22f, 0.90f) : new Color(0.76f, 0.68f, 0.54f, 0.85f);
            if (slot.Beam != null && GodotObject.IsInstanceValid(slot.Beam)) slot.Beam.Visible = false;
            ApplyImpactPuffSlot(ref slot, impactPos, slot.PuffCol);
        }

        public void Update(float dt)
        {
            if (_root == null || dt <= 0f || (_activeCount <= 0 && _activeVfxCount <= 0 && _muzzleElapsed <= 0f)) return;
            var step = Math.Clamp(dt, 0f, 0.25f);
            var stillActive = 0;

            for (var i = 0; i < MaxPoolSize; i++)
            {
                if (!_slots[i].Active) continue;
                UpdateSlot(ref _slots[i], step);
                if (_slots[i].Active) stillActive++;
            }
            _activeCount = stillActive;
            TickShotVfx(step);
        }

        private void InitShotVfxPool()
        {
            _muzzleMat = new StandardMaterial3D { AlbedoColor = new Color(1.0f, 0.86f, 0.35f, 0.95f), Transparency = BaseMaterial3D.TransparencyEnum.Alpha, ShadingMode = BaseMaterial3D.ShadingModeEnum.Unshaded };
            _muzzleFlash = new MeshInstance3D { Name = "CombatMuzzleFlash", Mesh = new SphereMesh { Radius = 0.5f, Height = 1.0f, RadialSegments = 8, Rings = 4 }, MaterialOverride = _muzzleMat, CastShadow = GeometryInstance3D.ShadowCastingSetting.Off, Visible = false };
            _root.AddChild(_muzzleFlash);
            var beamMesh = new BoxMesh { Size = Vector3.One };
            var puffMesh = new SphereMesh { Radius = 0.22f, Height = 0.44f, RadialSegments = 8, Rings = 4 };
            for (var i = 0; i < TracerPoolSize; i++)
            {
                var bm = new StandardMaterial3D { AlbedoColor = Colors.Yellow, Transparency = BaseMaterial3D.TransparencyEnum.Alpha, ShadingMode = BaseMaterial3D.ShadingModeEnum.Unshaded };
                var pm = new StandardMaterial3D { AlbedoColor = Colors.White, Transparency = BaseMaterial3D.TransparencyEnum.Alpha, ShadingMode = BaseMaterial3D.ShadingModeEnum.Unshaded };
                var beam = new MeshInstance3D { Name = $"BulletTracer_{i}", Mesh = beamMesh, MaterialOverride = bm, CastShadow = GeometryInstance3D.ShadowCastingSetting.Off, Visible = false };
                var puff = new MeshInstance3D { Name = $"ImpactPuff_{i}", Mesh = puffMesh, MaterialOverride = pm, CastShadow = GeometryInstance3D.ShadowCastingSetting.Off, Visible = false };
                _root.AddChild(beam); _root.AddChild(puff);
                _tracers[i] = new TracerSlot { Beam = beam, Puff = puff, BeamMat = bm, PuffMat = pm };
            }
        }

        private void ApplyImpactPuffSlot(ref TracerSlot slot, Vector3 pos, Color col)
        {
            if (slot.Puff == null || !GodotObject.IsInstanceValid(slot.Puff)) return;
            slot.PuffMat.AlbedoColor = col;
            slot.Puff.GlobalPosition = pos;
            slot.Puff.Scale = Vector3.One * 0.45f;
            slot.Puff.Visible = !_hidden;
        }

        private void TickShotVfx(float dt)
        {
            if (_muzzleElapsed > 0f)
            {
                _muzzleElapsed -= dt;
                if (_muzzleFlash != null && GodotObject.IsInstanceValid(_muzzleFlash))
                    _muzzleFlash.Visible = _muzzleElapsed > 0f && !_hidden;
            }
            var live = 0;
            for (var i = 0; i < TracerPoolSize; i++)
            {
                ref var s = ref _tracers[i];
                if (!s.Active) continue;
                s.Elapsed += dt;
                if (s.Elapsed >= s.Duration)
                {
                    s.Active = false;
                    if (s.Beam != null && GodotObject.IsInstanceValid(s.Beam)) s.Beam.Visible = false;
                    if (s.Puff != null && GodotObject.IsInstanceValid(s.Puff)) s.Puff.Visible = false;
                    continue;
                }
                live++;
                var t = Math.Clamp(s.Elapsed / s.Duration, 0f, 1f);
                var alpha = 1f - t;
                s.BeamMat.AlbedoColor = new Color(s.BeamCol.R, s.BeamCol.G, s.BeamCol.B, s.BeamCol.A * alpha);
                s.PuffMat.AlbedoColor = new Color(s.PuffCol.R, s.PuffCol.G, s.PuffCol.B, s.PuffCol.A * alpha);
                if (s.Puff != null && GodotObject.IsInstanceValid(s.Puff)) s.Puff.Scale = Vector3.One * (0.45f + t * 1.15f);
            }
            _activeVfxCount = live;
        }

        private void UpdateSlot(ref PopupSlot slot, float dt)
        {
            slot.Elapsed += dt;
            var lbl = slot.Label;
            if (slot.Elapsed >= slot.Duration || lbl == null || !GodotObject.IsInstanceValid(lbl))
            {
                slot.Active = false;
                if (lbl != null && GodotObject.IsInstanceValid(lbl)) lbl.Visible = false;
                return;
            }

            var t = Math.Clamp(slot.Elapsed / slot.Duration, 0f, 1f);
            var inv = 1f - t;
            var easeOut = 1f - inv * inv * inv;

            // Subtle elastic pop-in on first 14% of life, then steady glide upward.
            var popScale = t < 0.14f
                ? slot.BaseScale * (0.72f + 0.38f * (t / 0.14f))
                : slot.BaseScale * (1.10f - 0.10f * Math.Clamp((t - 0.14f) / 0.22f, 0f, 1f));

            var alpha = t < 0.62f ? 1f : Math.Clamp(1f - MathF.Pow((t - 0.62f) / 0.38f, 2f), 0f, 1f);

            lbl.GlobalPosition = slot.StartPos
                + new Vector3(slot.DriftOffset.X * (0.35f + 0.65f * easeOut), easeOut * slot.RiseM, slot.DriftOffset.Z * (0.35f + 0.65f * easeOut));
            lbl.Scale = Vector3.One * popScale;
            lbl.Modulate = new Color(slot.BaseColor.R, slot.BaseColor.G, slot.BaseColor.B, alpha);
            lbl.OutlineModulate = new Color(OutlineBase.R, OutlineBase.G, OutlineBase.B, alpha);
            lbl.Visible = !_hidden;
        }

        public CombatFeedbackSelfTestReport RunHeadlessSelfTest(GodotSquadFormationVisuals formations, Vector3 anchor)
        {
            var prevHidden = _hidden;
            var prevTotal = _totalSpawned;
            SetHidden(false);
            ClearAll();

            SpawnDamage(anchor + new Vector3(0.8f, 2.0f, 0f), 28, false);
            SpawnDamage(anchor + new Vector3(-0.9f, 2.2f, 0.4f), 64, true);
            SpawnDefense(anchor + new Vector3(0.2f, 2.1f, -0.8f), true);
            SpawnHeal(anchor + new Vector3(0f, 2.3f, 0f), "+35 HP BANDAGED");
            SpawnLootOrCraft(anchor + new Vector3(1.1f, 1.9f, 0.5f), "CRAFTED");
            SpawnOrder(anchor + new Vector3(0f, 2.5f, 1.0f), "WEDGE");

            var spawned = _totalSpawned - prevTotal;
            for (var i = 0; i < 3; i++) Update(0.20f);
            var activeMid = _activeCount;
            for (var i = 0; i < 16; i++) Update(0.20f);
            var activeEnd = _activeCount;

            var ringCount = 0;
            var pipCount = 0;
            var formOk = true;
            if (formations != null)
            {
                formations.RunHeadlessFormationCheck(anchor, out ringCount, out pipCount, out formOk);
            }

            // Prove melee 1 -> 2 -> 3 combo cadence, finisher impulse & window expiry reset
            var comboTracker = new MeleeComboCadenceTracker();
            var h1 = comboTracker.RegisterHit();
            comboTracker.Tick(0.45f);
            var h2 = comboTracker.RegisterHit();
            comboTracker.Tick(0.45f);
            var h3 = comboTracker.RegisterHit();
            comboTracker.Tick(0.80f);
            var comboOk = h1.ComboStep == 1 && h2.ComboStep == 2 && h3.ComboStep == 3
                && h3.IsFinisher && h3.DamageMult >= 1.45f && h3.HitImpulseMps >= 6.0f
                && h2.DamageMult > h1.DamageMult && h3.DamageMult > h2.DamageMult
                && comboTracker.CurrentStep == 0;

            ClearAll();
            SetHidden(prevHidden);

            var ok = PoolSize == MaxPoolSize && spawned == 6 && activeMid == 6 && activeEnd == 0 && formOk && comboOk && ringCount == 4 && pipCount == 4;
            return new CombatFeedbackSelfTestReport(ok, PoolSize, spawned, ringCount, pipCount);
        }

        private static Color ResolveKindColor(CombatFeedbackKind kind) => kind switch
        {
            CombatFeedbackKind.Crit => ColorCrit,
            CombatFeedbackKind.BlockOrDodge => ColorBlock,
            CombatFeedbackKind.Heal => ColorHeal,
            CombatFeedbackKind.LootOrCraft => ColorLoot,
            CombatFeedbackKind.Order => ColorOrder,
            _ => ColorDamage
        };

        private Vector3 ResolveNonOverlappingPos(Vector3 requestedPos, int skipIdx)
        {
            var pos = requestedPos;
            for (var pass = 0; pass < 4; pass++)
            {
                var collided = false;
                for (var i = 0; i < MaxPoolSize; i++)
                {
                    if (i == skipIdx || !_slots[i].Active || _slots[i].Label == null) continue;
                    var other = _slots[i].Label.GlobalPosition;
                    var dx = pos.X - other.X;
                    var dz = pos.Z - other.Z;
                    if (dx * dx + dz * dz < 6.25f && MathF.Abs(pos.Y - other.Y) < 0.92f)
                    {
                        pos.Y += 0.96f;
                        collided = true;
                        break;
                    }
                }
                if (!collided) break;
            }
            return pos;
        }

        private static Vector3 ComputeAutoSpread(int slotIndex)
        {
            var angle = (slotIndex % 8) * (MathF.PI * 0.25f) + 0.35f;
            return new Vector3(MathF.Cos(angle) * 0.55f, 0f, MathF.Sin(angle) * 0.55f);
        }
    }
}
