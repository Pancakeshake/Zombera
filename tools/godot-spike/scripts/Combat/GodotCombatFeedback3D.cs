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
        private const float DefaultRiseM = 1.45f;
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
            slot.Duration = Math.Clamp(durationSec, 0.5f, 6.0f);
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

        public void Update(float dt)
        {
            if (_root == null || _activeCount <= 0 || dt <= 0f) return;
            var step = Math.Clamp(dt, 0f, 0.25f);
            var stillActive = 0;

            for (var i = 0; i < MaxPoolSize; i++)
            {
                if (!_slots[i].Active) continue;
                UpdateSlot(ref _slots[i], step);
                if (_slots[i].Active) stillActive++;
            }
            _activeCount = stillActive;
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
