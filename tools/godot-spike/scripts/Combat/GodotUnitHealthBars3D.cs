// GodotUnitHealthBars3D.cs — Pooled 3D diegetic overhead health/armour/bleed bars (32 slots)
// for live squad members (#1-#4) and nearby/damaged zombies, plus a compact overhead leader
// combat action/reload progress bar. Zero per-frame allocations, auto-hidden on HideHud/menus.

using System;
using System.Collections.Generic;
using Godot;
using ZomberaOrchHub.WorldSim;
using ZomberaOrchHub.WorldSim.Playtest;

namespace Zombera.GodotSpike
{
    public readonly struct UnitBarsSelfTestReport
    {
        public readonly bool Ok, ActionBarOk;
        public readonly int PoolSize, SquadBars, EnemyBars;

        public UnitBarsSelfTestReport(bool ok, int poolSize, int squadBars, int enemyBars, bool actionBarOk)
        { Ok = ok; PoolSize = poolSize; SquadBars = squadBars; EnemyBars = enemyBars; ActionBarOk = actionBarOk; }

        public string FormatSmokeLine() =>
            $"[UnitBars] SelfTest={(Ok ? "PASS" : "FAIL")} PoolSize={PoolSize} SquadBars={SquadBars} EnemyBars={EnemyBars} ActionBarOk={ActionBarOk}";
    }

    public sealed class GodotUnitHealthBars3D
    {
        public const int MaxPoolSize = 32;
        private const int MaxSquadBars = 4;
        private const int MaxEnemyBars = 8;
        private const int MaxEngagedBadges = 2;
        private const float MaxZombieBarRangeSq = 36f * 36f;
        private const float BadgeRangeSq = 14f * 14f;
        private const float MinBadgeSeparationSq = 1.6f * 1.6f;
        private const float BarWidth = 1.06f;

        private static readonly Color BgColor = new(0.03f, 0.04f, 0.06f, 0.94f);
        private static readonly Color SquadHpHigh = new(0.18f, 0.90f, 0.50f, 0.96f);
        private static readonly Color SquadHpMid = new(0.96f, 0.72f, 0.20f, 0.96f);
        private static readonly Color SquadHpLow = new(0.95f, 0.24f, 0.24f, 0.96f);
        private static readonly Color ArmourColor = new(0.42f, 0.74f, 0.96f, 0.94f);
        private static readonly Color EnemyHpColor = new(0.92f, 0.18f, 0.24f, 0.96f);
        private static readonly Color BleedDotColor = new(1.00f, 0.14f, 0.20f, 1.00f);
        private static readonly Color EngagedColor = new(1.00f, 0.42f, 0.28f, 1.00f);
        private static readonly Color StaggerColor = new(1.00f, 0.84f, 0.26f, 1.00f);
        private static readonly Color ActionFillDefault = new(0.98f, 0.76f, 0.24f, 0.96f);

        private struct BarSlot
        {
            public Node3D Root;
            public MeshInstance3D FillQuad, ArmourQuad, BleedDot;
            public Label3D BadgeLabel;
            public StandardMaterial3D FillMat, BleedMat;
        }

        private readonly BarSlot[] _slots = new BarSlot[MaxPoolSize];
        private readonly List<(int Idx, float DistSq)> _zombieScratch = new(32);
        private readonly Vector2[] _badgePlacedXZ = new Vector2[MaxEngagedBadges];

        private Node3D _root, _actionRoot;
        private QuadMesh _unitQuad;
        private StandardMaterial3D _bgMat, _armourMat, _actionFillMat;
        private MeshInstance3D _actionFill;
        private Label3D _actionLabel;

        private bool _hidden, _showUnitBars = true;
        private float _animTime, _actionElapsed, _actionDuration;
        private string _actionCaption = "";
        private Color _actionColor = ActionFillDefault;

        public int PoolSize => _root == null ? 0 : MaxPoolSize;
        public bool ShowUnitBars { get => _showUnitBars; set => _showUnitBars = value; }
        public int ActiveSquadBarCount { get; private set; }
        public int ActiveEnemyBarCount { get; private set; }
        public bool ActionBarActive { get; private set; }

        public void Initialize(Node3D parent, bool initiallyHidden = false)
        {
            if (parent == null || _root != null) return;
            _hidden = initiallyHidden;
            _root = new Node3D { Name = "GodotUnitHealthBars3D", Visible = !_hidden && _showUnitBars };
            _root.TreeExiting += Shutdown;
            parent.AddChild(_root);

            _unitQuad = new QuadMesh { Size = Vector2.One };
            _bgMat = MakePlateMat(BgColor, 8);
            _armourMat = MakePlateMat(ArmourColor, 9);
            for (var i = 0; i < MaxPoolSize; i++) _slots[i] = CreateBarSlot(i);
            BuildActionBar();
        }

        public void SetHidden(bool hidden)
        {
            _hidden = hidden;
            if (_root != null && GodotObject.IsInstanceValid(_root)) _root.Visible = !_hidden && _showUnitBars;
        }

        public void Shutdown()
        {
            HideUnusedFrom(0);
            if (_actionRoot != null && GodotObject.IsInstanceValid(_actionRoot)) _actionRoot.Visible = false;
            ActiveSquadBarCount = 0; ActiveEnemyBarCount = 0; ActionBarActive = false;
            _actionDuration = 0f; _actionElapsed = 0f;
        }

        public void TriggerLeaderAction(string caption, float durationSec = 1.6f, Color? fillColor = null)
        {
            if (string.IsNullOrWhiteSpace(caption)) return;
            _actionCaption = caption.Trim().ToUpperInvariant();
            _actionDuration = Math.Clamp(durationSec, 0.35f, 4.0f);
            _actionElapsed = 0f;
            _actionColor = fillColor ?? ActionFillDefault;
        }

        public void Update(
            GameSimFrame frame, PlaytestStateSnapshot playtest, Camera3D camera,
            Func<float, float, float> sampleGroundY, bool hideOverlay, float dt)
        {
            if (_root == null) return;
            var visible = _showUnitBars && !hideOverlay && !_hidden;
            _root.Visible = visible;
            if (!visible) return;

            var step = Math.Clamp(dt, 0f, 0.1f);
            _animTime += step;
            if (_actionDuration > 0f && (_actionElapsed += step) >= _actionDuration) _actionDuration = 0f;

            var camValid = camera != null && GodotObject.IsInstanceValid(camera);
            var camBasis = camValid ? camera.GlobalBasis : Basis.Identity;
            var camPos = camValid ? camera.GlobalPosition : new Vector3(0f, 14f, 14f);

            var cursor = 0;
            ActiveSquadBarCount = RenderSquadBars(frame, playtest, camBasis, camPos, sampleGroundY, ref cursor);
            ActiveEnemyBarCount = RenderEnemyBars(frame, camBasis, camPos, sampleGroundY, ref cursor);
            HideUnusedFrom(cursor);
            UpdateLeaderActionBar(frame, playtest, camBasis, camPos, sampleGroundY);
        }

        public UnitBarsSelfTestReport RunHeadlessSelfTest(Vector3 anchor)
        {
            var prevHidden = _hidden; var prevShow = _showUnitBars;
            _showUnitBars = true; SetHidden(false);
            var testFrame = BuildSyntheticFrame(anchor);
            var testPt = new PlaytestStateSnapshot
            {
                Health = new PlaytestHealthSnapshot { Hp = 76f, MaxHp = 100f, BleedRate = 0.45f },
                Combat = new PlaytestCombatSnapshot { IsReloading = true, ReloadProgress01 = 0.55f }
            };
            TriggerLeaderAction("RELOADING", 1.2f, ActionFillDefault);
            Update(testFrame, testPt, null, null, false, 0.05f);
            int squadBars = ActiveSquadBarCount, enemyBars = ActiveEnemyBarCount;
            var actionOk = ActionBarActive;

            testPt.Combat.IsReloading = false;
            for (var i = 0; i < 16; i++) Update(testFrame, testPt, null, null, false, 0.10f);
            var cleared = !ActionBarActive;

            Shutdown(); _showUnitBars = prevShow; SetHidden(prevHidden);
            var ok = PoolSize == MaxPoolSize && squadBars == 4 && enemyBars == 6 && actionOk && cleared;
            return new UnitBarsSelfTestReport(ok, PoolSize, squadBars, enemyBars, actionOk && cleared);
        }

        private int RenderSquadBars(
            GameSimFrame frame, PlaytestStateSnapshot playtest,
            Basis camBasis, Vector3 camPos, Func<float, float, float> sampleGroundY, ref int cursor)
        {
            var squad = frame?.Squad;
            if (squad == null || squad.Count == 0) return 0;

            var count = Math.Min(squad.Count, MaxSquadBars);
            var leadBleed = playtest?.Health?.BleedRate > 0.01f;
            var leadHp = playtest?.Health != null && playtest.Health.MaxHp > 0f
                ? Math.Clamp(playtest.Health.Hp / playtest.Health.MaxHp, 0f, 1f) : 1f;

            for (var i = 0; i < count && cursor < MaxPoolSize; i++)
            {
                var m = squad[i];
                var hp = Math.Clamp(m.Health / 100f, 0f, 1f);
                if (i == 0 && playtest?.Health != null) hp = MathF.Min(leadHp, hp);
                var hpCol = hp > 0.55f ? SquadHpHigh : (hp > 0.28f ? SquadHpMid : SquadHpLow);
                var y = (sampleGroundY != null ? sampleGroundY(m.X, m.Z) : m.Y) + 2.18f;
                ConfigureSlot(ref _slots[cursor++], new Vector3(m.X, y, m.Z), camBasis, camPos, hp, hpCol, true, i == 0 ? 0.80f : 0.55f, (i == 0 && leadBleed) || hp < 0.72f, "");
            }
            return count;
        }

        private int RenderEnemyBars(
            GameSimFrame frame, Basis camBasis, Vector3 camPos, Func<float, float, float> sampleGroundY, ref int cursor)
        {
            var zombies = frame?.Zombies;
            if (zombies == null || zombies.Count == 0) return 0;

            var fx = frame.Player != null ? frame.Player.X : frame.FocusX;
            var fz = frame.Player != null ? frame.Player.Z : frame.FocusZ;
            _zombieScratch.Clear();
            var fewZombies = zombies.Count <= 2;
            var closestIdx = -1;
            var closestDsq = float.MaxValue;
            for (var i = 0; i < zombies.Count; i++)
            {
                var z = zombies[i];
                var dSq = (z.X - fx) * (z.X - fx) + (z.Z - fz) * (z.Z - fz);
                if (dSq > MaxZombieBarRangeSq) continue;
                if (dSq < closestDsq) { closestDsq = dSq; closestIdx = i; }
                if (z.Health < 79.5f || (IsEngagedState(z.State) && fewZombies)) _zombieScratch.Add((i, dSq));
            }
            // Keep the single closest/targeted zombie's bar even at full health; suppress full-health ambient horde bars.
            if (closestIdx >= 0 && zombies[closestIdx].Health >= 79.5f && !(IsEngagedState(zombies[closestIdx].State) && fewZombies))
                _zombieScratch.Add((closestIdx, closestDsq));
            if (_zombieScratch.Count > 1) _zombieScratch.Sort((a, b) => a.DistSq.CompareTo(b.DistSq));

            var maxBars = Math.Min(MaxEnemyBars, MaxPoolSize - cursor);
            var shown = Math.Min(_zombieScratch.Count, maxBars);
            var badgesShown = 0;
            for (var k = 0; k < shown; k++)
            {
                var z = zombies[_zombieScratch[k].Idx];
                var y = (sampleGroundY != null ? sampleGroundY(z.X, z.Z) : z.Y) + 2.10f;
                var badge = ResolveZombieBadge(z.State);
                if (!string.IsNullOrEmpty(badge) && (_zombieScratch[k].DistSq > BadgeRangeSq || !CanPlaceBadgeAt(z.X, z.Z, ref badgesShown))) badge = "";
                ConfigureSlot(ref _slots[cursor++], new Vector3(z.X, y, z.Z), camBasis, camPos, Math.Clamp(z.Health / 80f, 0.04f, 1f), EnemyHpColor, false, 0f, false, badge);
            }
            return shown;
        }

        private bool CanPlaceBadgeAt(float x, float z, ref int badgesShown)
        {
            if (badgesShown >= MaxEngagedBadges) return false;
            for (var i = 0; i < badgesShown; i++)
            {
                var dx = _badgePlacedXZ[i].X - x; var dz = _badgePlacedXZ[i].Y - z;
                if (dx * dx + dz * dz < MinBadgeSeparationSq) return false;
            }
            _badgePlacedXZ[badgesShown++] = new Vector2(x, z);
            return true;
        }

        private void ConfigureSlot(
            ref BarSlot slot, Vector3 worldPos, Basis camBasis, Vector3 camPos,
            float hpFrac, Color hpColor, bool showArmour, float armourFrac, bool bleeding, string badge)
        {
            var scale = Math.Clamp(worldPos.DistanceTo(camPos) * 0.056f, 0.72f, 1.48f);
            slot.Root.Visible = true; slot.Root.GlobalPosition = worldPos;
            slot.Root.Basis = camBasis; slot.Root.Scale = Vector3.One * scale;

            var fillW = MathF.Max(0.02f, BarWidth * Math.Clamp(hpFrac, 0f, 1f));
            slot.FillQuad.Scale = new Vector3(fillW, 0.105f, 1f);
            slot.FillQuad.Position = new Vector3(-BarWidth * 0.5f + fillW * 0.5f, showArmour ? 0.028f : 0f, 0.004f);
            slot.FillMat.AlbedoColor = hpColor;

            slot.ArmourQuad.Visible = showArmour && armourFrac > 0.01f;
            if (slot.ArmourQuad.Visible)
            {
                var armW = MathF.Max(0.02f, BarWidth * Math.Clamp(armourFrac, 0f, 1f));
                slot.ArmourQuad.Scale = new Vector3(armW, 0.042f, 1f);
                slot.ArmourQuad.Position = new Vector3(-BarWidth * 0.5f + armW * 0.5f, -0.058f, 0.004f);
            }

            slot.BleedDot.Visible = bleeding;
            if (bleeding)
            {
                var p = 0.55f + 0.45f * MathF.Sin(_animTime * 7.5f);
                slot.BleedDot.Scale = Vector3.One * (0.12f + p * 0.05f);
                slot.BleedMat.AlbedoColor = new Color(BleedDotColor.R, BleedDotColor.G, BleedDotColor.B, 0.55f + p * 0.45f);
            }

            slot.BadgeLabel.Visible = !string.IsNullOrEmpty(badge);
            if (!slot.BadgeLabel.Visible) return;
            slot.BadgeLabel.Text = badge;
            slot.BadgeLabel.Modulate = badge == "STAGGERED" ? StaggerColor : EngagedColor;
        }

        private void UpdateLeaderActionBar(
            GameSimFrame frame, PlaytestStateSnapshot playtest,
            Basis camBasis, Vector3 camPos, Func<float, float, float> sampleGroundY)
        {
            var reloading = playtest?.Combat?.IsReloading == true;
            ActionBarActive = reloading || _actionDuration > 0f;
            _actionRoot.Visible = ActionBarActive;
            if (!ActionBarActive) return;

            var frac = reloading ? Math.Clamp(playtest.Combat.ReloadProgress01, 0.05f, 1f) : Math.Clamp(_actionElapsed / MathF.Max(0.01f, _actionDuration), 0.05f, 1f);
            var lx = frame?.Squad?.Count > 0 ? frame.Squad[0].X : (frame?.Player?.X ?? 0f);
            var lz = frame?.Squad?.Count > 0 ? frame.Squad[0].Z : (frame?.Player?.Z ?? 0f);
            var pos = new Vector3(lx, (sampleGroundY != null ? sampleGroundY(lx, lz) : 0f) + 2.72f, lz);

            _actionRoot.GlobalPosition = pos; _actionRoot.Basis = camBasis;
            _actionRoot.Scale = Vector3.One * Math.Clamp(pos.DistanceTo(camPos) * 0.056f, 0.72f, 1.48f);
            var fillW = MathF.Max(0.03f, BarWidth * frac);
            _actionFill.Scale = new Vector3(fillW, 0.078f, 1f);
            _actionFill.Position = new Vector3(-BarWidth * 0.5f + fillW * 0.5f, 0f, 0.005f);
            _actionFillMat.AlbedoColor = _actionColor;
            _actionLabel.Text = reloading ? "RELOADING" : _actionCaption;
        }

        private BarSlot CreateBarSlot(int idx)
        {
            var r = new Node3D { Name = $"UnitBar_{idx:D2}", Visible = false };
            var fillMat = MakePlateMat(SquadHpHigh, 9);
            var bleedMat = MakePlateMat(BleedDotColor, 10);
            var fill = MakeQuad("Fill", fillMat, new Vector3(BarWidth, 0.105f, 1f), new Vector3(0f, 0.025f, 0.004f));
            var armour = MakeQuad("Armour", _armourMat, new Vector3(BarWidth, 0.042f, 1f), new Vector3(0f, -0.058f, 0.004f));
            var bleed = MakeQuad("Bleed", bleedMat, new Vector3(0.14f, 0.14f, 1f), new Vector3(BarWidth * 0.5f + 0.14f, 0f, 0.006f));
            bleed.Visible = false;
            var badge = MakeLabel("Badge", new Vector3(0f, 0.26f, 0.008f), Colors.White); badge.Visible = false;

            r.AddChild(MakeQuad("Bg", _bgMat, new Vector3(BarWidth + 0.16f, 0.26f, 1f), Vector3.Zero));
            r.AddChild(fill); r.AddChild(armour); r.AddChild(bleed); r.AddChild(badge);
            _root.AddChild(r);
            return new BarSlot { Root = r, FillQuad = fill, ArmourQuad = armour, BleedDot = bleed, BadgeLabel = badge, FillMat = fillMat, BleedMat = bleedMat };
        }

        private void BuildActionBar()
        {
            _actionRoot = new Node3D { Name = "LeaderActionBar", Visible = false };
            _actionFillMat = MakePlateMat(ActionFillDefault, 10);
            _actionRoot.AddChild(MakeQuad("ActionBg", _bgMat, new Vector3(BarWidth + 0.16f, 0.18f, 1f), Vector3.Zero));
            _actionFill = MakeQuad("ActionFill", _actionFillMat, new Vector3(BarWidth * 0.5f, 0.095f, 1f), new Vector3(0f, 0f, 0.005f));
            _actionLabel = MakeLabel("ActionCaption", new Vector3(0f, 0.22f, 0.008f), new Color(1f, 0.92f, 0.65f, 1f));
            _actionRoot.AddChild(_actionFill); _actionRoot.AddChild(_actionLabel); _root.AddChild(_actionRoot);
        }

        private void HideUnusedFrom(int start) { for (var i = start; i < MaxPoolSize; i++) if (_slots[i].Root != null && GodotObject.IsInstanceValid(_slots[i].Root)) _slots[i].Root.Visible = false; }
        private MeshInstance3D MakeQuad(string name, Material mat, Vector3 scale, Vector3 pos) => new() { Name = name, Mesh = _unitQuad, MaterialOverride = mat, Scale = scale, Position = pos, CastShadow = GeometryInstance3D.ShadowCastingSetting.Off };
        private static Label3D MakeLabel(string name, Vector3 pos, Color col) => new() { Name = name, PixelSize = 0.0054f, FontSize = 30, OutlineSize = 10, Modulate = col, OutlineModulate = new Color(0.03f, 0.03f, 0.05f, 1f), NoDepthTest = true, RenderPriority = 12, OutlineRenderPriority = 11, Shaded = false, DoubleSided = true, Position = pos };
        private static StandardMaterial3D MakePlateMat(Color col, int prio) => new() { AlbedoColor = col, ShadingMode = BaseMaterial3D.ShadingModeEnum.Unshaded, Transparency = BaseMaterial3D.TransparencyEnum.Alpha, NoDepthTest = true, RenderPriority = prio, CullMode = BaseMaterial3D.CullModeEnum.Disabled };
        private static bool IsEngagedState(string s) => !string.IsNullOrEmpty(s) && (s.Contains("chas", StringComparison.OrdinalIgnoreCase) || s.Contains("attack", StringComparison.OrdinalIgnoreCase) || s.Contains("stagger", StringComparison.OrdinalIgnoreCase));
        private static string ResolveZombieBadge(string s) => string.IsNullOrEmpty(s) ? "" : (s.Contains("stagger", StringComparison.OrdinalIgnoreCase) ? "STAGGERED" : (IsEngagedState(s) ? "ENGAGED" : ""));

        private static GameSimFrame BuildSyntheticFrame(Vector3 a) => new()
        {
            FocusX = a.X, FocusZ = a.Z, Player = new GameSimPlayerDto { X = a.X, Y = a.Y, Z = a.Z },
            Squad = new List<GameSimSquadDto>
            {
                new() { Id = 1, X = a.X, Y = a.Y, Z = a.Z, Health = 92f }, new() { Id = 2, X = a.X - 2f, Y = a.Y, Z = a.Z + 1f, Health = 64f },
                new() { Id = 3, X = a.X + 2f, Y = a.Y, Z = a.Z + 1f, Health = 85f }, new() { Id = 4, X = a.X, Y = a.Y, Z = a.Z - 2f, Health = 48f }
            },
            Zombies = new List<GameSimZombieDto>
            {
                new() { Id = 101, X = a.X + 4f, Y = a.Y, Z = a.Z + 2f, Health = 52f, State = "chasing" }, new() { Id = 102, X = a.X + 5f, Y = a.Y, Z = a.Z + 3f, Health = 34f, State = "staggered" },
                new() { Id = 103, X = a.X + 6f, Y = a.Y, Z = a.Z + 1f, Health = 68f, State = "attacking" }, new() { Id = 104, X = a.X - 5f, Y = a.Y, Z = a.Z + 4f, Health = 40f, State = "chasing" },
                new() { Id = 105, X = a.X - 4f, Y = a.Y, Z = a.Z - 3f, Health = 72f, State = "wandering" }, new() { Id = 106, X = a.X + 3f, Y = a.Y, Z = a.Z - 5f, Health = 22f, State = "staggered" }
            }
        };
    }
}
