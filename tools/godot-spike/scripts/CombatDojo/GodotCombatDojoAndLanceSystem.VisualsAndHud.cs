// GodotCombatDojoAndLanceSystem.VisualsAndHud.cs — Lane A8 / G56 3D Couched Mounted Lance charge
// trail & kinetic impact burst (.SrgbToLinear(), CastShadow = Off), hit-stop audio cue,
// and Crimson HUD High-Ground Elevation Bonus / Couched Lance / Dojo Preset banner overlay.

using System;
using Godot;
using CT = Zombera.GodotSpike.GodotCrimsonTheme;

namespace Zombera.GodotSpike
{
    public sealed partial class GodotCombatDojoAndLanceSystem
    {
        private const int MaxLanceTrailSegs = 24;
        private const int MaxLanceBurstSparks = 16;

        private struct LanceTrailSegment
        {
            public bool Active;
            public Vector3 Pos, Dir;
            public float AgeSec, MaxAgeSec, LengthM;
            public bool IsImpactBurst;
        }

        private static readonly Color ColLanceTrailHead = new(1.00f, 0.92f, 0.52f, 0.88f);
        private static readonly Color ColLanceTrailTail = new(0.92f, 0.24f, 0.14f, 0.30f);
        private static readonly Color ColLanceBurst = new(1.00f, 0.78f, 0.26f, 0.96f);

        private readonly LanceTrailSegment[] _lanceTrail = new LanceTrailSegment[MaxLanceTrailSegs + MaxLanceBurstSparks];
        private Node3D _dojoRoot;
        private MultiMesh _lanceTrailMm;
        private CombatDojoHudOverlay _dojoHud;
        private int _lanceTrailCursor;
        private float _trailEmitAccum;
        private float _bannerTimerSec;
        private string _bannerText = "";

        public bool DojoHudReady => _dojoHud != null;

        private void InitializeDojoVisualsAndHud(ZomberaMain host)
        {
            if (host == null || _dojoRoot != null) return;
            _dojoRoot = new Node3D { Name = "G56CombatDojoVisuals" };
            host.AddChild(_dojoRoot);

            var mm = new MultiMesh
            {
                TransformFormat = MultiMesh.TransformFormatEnum.Transform3D,
                UseColors = true,
                InstanceCount = _lanceTrail.Length,
                VisibleInstanceCount = 0,
                Mesh = new BoxMesh { Size = new Vector3(0.055f, 0.055f, 1.0f) }
            };
            var mat = new StandardMaterial3D
            {
                VertexColorUseAsAlbedo = true,
                ShadingMode = BaseMaterial3D.ShadingModeEnum.Unshaded,
                Transparency = BaseMaterial3D.TransparencyEnum.Alpha,
                BlendMode = BaseMaterial3D.BlendModeEnum.Add,
                DepthDrawMode = BaseMaterial3D.DepthDrawModeEnum.Disabled,
                CullMode = BaseMaterial3D.CullModeEnum.Disabled
            };
            _dojoRoot.AddChild(new MultiMeshInstance3D
            {
                Name = "CouchedLanceChargeTrail",
                Multimesh = mm,
                MaterialOverride = mat,
                CastShadow = GeometryInstance3D.ShadowCastingSetting.Off
            });
            _lanceTrailMm = mm;

            _dojoHud = new CombatDojoHudOverlay();
            var hudLayer = host.GetNodeOrNull<CanvasLayer>("CrimsonContainmentUi");
            if (hudLayer != null) hudLayer.AddChild(_dojoHud);
            else { var fb = new CanvasLayer { Name = "G56DojoHudLayer", Layer = 5 }; host.AddChild(fb); fb.AddChild(_dojoHud); }
        }

        private void DisposeDojoVisualsAndHud()
        {
            Array.Clear(_lanceTrail, 0, _lanceTrail.Length);
            if (_dojoHud != null && GodotObject.IsInstanceValid(_dojoHud)) _dojoHud.QueueFree();
            if (_dojoRoot != null && GodotObject.IsInstanceValid(_dojoRoot)) _dojoRoot.QueueFree();
            _dojoHud = null; _dojoRoot = null; _lanceTrailMm = null;
        }

        private void NotifyDojoDuelBanner(CombatDojoPreset preset, DojoDuelResult result)
        {
            var parryPct = (int)MathF.Round(result.ParryRate * 100f);
            _bannerText = $"DOJO [{preset.DisplayName}]  WIN: {result.Winner}  |  DPS {result.Dps:F1}  |  PARRY {parryPct}%  |  STAGGERS {result.Staggers}";
            _bannerTimerSec = 4.0f;
            PlayDojoCue("ui_click", ResolveDojoPlayerPos());
        }

        private void TriggerCouchedLanceImpactFx(float impactDamage, float speedMps, bool unhorsed)
        {
            if (_host == null) return;
            var pos = ResolveDojoPlayerPos() + new Vector3(0f, 1.35f, 0f);
            for (var i = 0; i < MaxLanceBurstSparks; i++)
            {
                var ang = i * (MathF.Tau / MaxLanceBurstSparks);
                var dir = new Vector3(MathF.Cos(ang), 0.25f + (i % 3) * 0.22f, MathF.Sin(ang)).Normalized();
                EmitLanceSegment(pos + dir * 0.35f, dir, 0.32f, 0.65f, isBurst: true);
            }
            var tag = unhorsed ? "UNHORSED!" : "COUCHED IMPACT!";
            _bannerText = $"{tag}  {impactDamage:F0} DMG  @ {speedMps:F1} m/s  (HIT-STOP)";
            _bannerTimerSec = 2.4f;
            PlayDojoCue("melee_hit", pos);
        }

        private void SyncDojoVisualsAndHud(float dt, float mountSpeedMps, bool mounted)
        {
            if (_bannerTimerSec > 0f) _bannerTimerSec = MathF.Max(0f, _bannerTimerSec - dt);
            UpdateLiveElevation();
            UpdateLanceChargeTrail(dt, mountSpeedMps, mounted);
            UpdateDojoHud(mountSpeedMps, mounted);
        }

        private void UpdateLiveElevation()
        {
            var zombies = _host?.LastFrame?.Zombies;
            var terrain = _host?.WorldScene?.Terrain;
            if (zombies == null || zombies.Count == 0 || terrain == null)
            {
                _liveElevation = new ElevationCombatModifier(0f, 1f, 1f, 1f, false, false);
                return;
            }

            var pPos = ResolveDojoPlayerPos();
            var bestD2 = 24f * 24f;
            var found = false;
            var targetPos = Vector3.Zero;
            for (var i = 0; i < zombies.Count; i++)
            {
                var z = zombies[i];
                var dx = z.X - pPos.X; var dz = z.Z - pPos.Z;
                var d2 = dx * dx + dz * dz;
                if (d2 >= bestD2) continue;
                bestD2 = d2; found = true;
                targetPos = new Vector3(z.X, terrain.Sample(z.X, z.Z), z.Z);
            }
            _liveElevation = found
                ? EvaluateElevation(pPos, targetPos)
                : new ElevationCombatModifier(0f, 1f, 1f, 1f, false, false);
        }

        private void UpdateLanceChargeTrail(float dt, float mountSpeedMps, bool mounted)
        {
            if (_lanceTrailMm == null) return;
            if (mounted && _couchedStanceActive && mountSpeedMps >= CouchedGallopMinSpeedMps)
            {
                _trailEmitAccum += dt;
                if (_trailEmitAccum >= 0.035f)
                {
                    _trailEmitAccum = 0f;
                    var pPos = ResolveDojoPlayerPos();
                    var yaw = _host?.LastFrame?.Player?.Yaw ?? 0f;
                    var fwd = new Vector3(MathF.Sin(yaw), 0f, MathF.Cos(yaw));
                    var tip = pPos + fwd * 1.65f + new Vector3(0f, 1.42f, 0f);
                    EmitLanceSegment(tip, fwd, 0.34f, Math.Clamp(mountSpeedMps * 0.14f, 1.1f, 2.6f), isBurst: false);
                }
            }

            var vis = 0;
            for (var i = 0; i < _lanceTrail.Length; i++)
            {
                if (!_lanceTrail[i].Active) continue;
                _lanceTrail[i].AgeSec += dt;
                if (_lanceTrail[i].AgeSec >= _lanceTrail[i].MaxAgeSec) { _lanceTrail[i].Active = false; continue; }

                var t = _lanceTrail[i].AgeSec / MathF.Max(0.05f, _lanceTrail[i].MaxAgeSec);
                if (_lanceTrail[i].IsImpactBurst) _lanceTrail[i].Pos += _lanceTrail[i].Dir * (dt * 6.5f);
                var dir = _lanceTrail[i].Dir.LengthSquared() > 1e-4f ? _lanceTrail[i].Dir.Normalized() : Vector3.Forward;
                var look = Basis.LookingAt(dir, MathF.Abs(dir.Y) > 0.92f ? Vector3.Right : Vector3.Up);
                var thick = (1f - t) * (_lanceTrail[i].IsImpactBurst ? 1.35f : 1.0f);
                var col = _lanceTrail[i].IsImpactBurst ? ColLanceBurst : ColLanceTrailHead.Lerp(ColLanceTrailTail, t);
                col.A = (1f - t) * 0.90f;
                _lanceTrailMm.SetInstanceTransform(vis, new Transform3D(look * Basis.FromScale(new Vector3(thick, thick, _lanceTrail[i].LengthM * (1f - 0.35f * t))), _lanceTrail[i].Pos));
                _lanceTrailMm.SetInstanceColor(vis++, col.SrgbToLinear());
            }
            _lanceTrailMm.VisibleInstanceCount = vis;
        }

        private void EmitLanceSegment(Vector3 pos, Vector3 dir, float maxAgeSec, float lengthM, bool isBurst)
        {
            _lanceTrail[_lanceTrailCursor] = new LanceTrailSegment { Active = true, Pos = pos, Dir = dir, AgeSec = 0f, MaxAgeSec = maxAgeSec, LengthM = lengthM, IsImpactBurst = isBurst };
            _lanceTrailCursor = (_lanceTrailCursor + 1) % _lanceTrail.Length;
        }

        private void UpdateDojoHud(float mountSpeedMps, bool mounted)
        {
            if (_dojoHud == null) return;
            var pt = _host?.Subsystems?.GameplaySystem as GodotPlaytestController;
            var blocked = _host == null || _host.IsQaHudHidden || !_host.IsHudVisible || pt?.IsMenuActive == true;
            var showAny = !blocked && (_liveElevation.IsHighGround || _liveElevation.IsUphill || _bannerTimerSec > 0f || (mounted && mountSpeedMps >= 5.5f));
            _dojoHud.Visible = showAny;
            if (!showAny) return;
            _dojoHud.UpdateState(_liveElevation, _couchedStanceActive, mounted, mountSpeedMps, _hitStopTimerSec > 0f, _bannerTimerSec > 0f ? _bannerText : "");
        }

        private Vector3 ResolveDojoPlayerPos()
        {
            var pr = _host?.Subsystems?.ActorSystem?.PlayerRoot;
            if (pr != null && GodotObject.IsInstanceValid(pr)) return pr.GlobalPosition;
            var p = _host?.LastFrame?.Player;
            var x = p?.X ?? _host?.CityCenter.X ?? 0f;
            var z = p?.Z ?? _host?.CityCenter.Y ?? 0f;
            var y = _host?.WorldScene?.Terrain?.Sample(x, z) ?? 0f;
            return new Vector3(x, y, z);
        }

        private void PlayDojoCue(string cue, Vector3 pos) =>
            (_host?.Subsystems?.GameplaySystem as GodotPlaytestController)?.AudioBridge?.PlaySpatialCue(cue, pos);
    }

    internal sealed partial class CombatDojoHudOverlay : Control
    {
        private ElevationCombatModifier _elev;
        private bool _couched, _mounted, _hitStop;
        private float _speedMps;
        private string _banner = "";

        public CombatDojoHudOverlay()
        {
            Name = "G56CombatDojoHudOverlay";
            MouseFilter = MouseFilterEnum.Ignore;
            SetAnchorsPreset(LayoutPreset.FullRect);
            Visible = false;
        }

        public void UpdateState(
            ElevationCombatModifier elev, bool couched, bool mounted, float speedMps, bool hitStop, string banner)
        {
            _elev = elev; _couched = couched; _mounted = mounted; _speedMps = speedMps; _hitStop = hitStop; _banner = banner ?? "";
            QueueRedraw();
        }

        public override void _Draw()
        {
            var font = ThemeDB.FallbackFont;
            if (font == null) return;
            var vp = GetViewportRect().Size;

            if (_elev.IsHighGround || _elev.IsUphill)
            {
                const float bw = 296f, bh = 28f;
                var bx = (vp.X - bw) * 0.5f;
                var by = 68f;
                var accent = _elev.IsHighGround ? CT.HpGood : CT.AmberWarn;
                var label = _elev.IsHighGround
                    ? $"HIGH GROUND +{MathF.Abs(_elev.HeightDeltaM):F1}m  |  +18% DMG  +12% GUARD"
                    : $"UPHILL -{MathF.Abs(_elev.HeightDeltaM):F1}m  |  -14% DMG  +15% STAM";
                DrawRect(new Rect2(bx, by, bw, bh), CT.PanelBg);
                DrawRect(new Rect2(bx, by, 4f, bh), accent);
                DrawRect(new Rect2(bx, by, bw, bh), accent, false, 1.2f);
                DrawString(font, new Vector2(bx + 12f, by + 19f), label, HorizontalAlignment.Left, bw - 18f, 11, accent);
            }

            if (_mounted && _speedMps >= 5.5f)
            {
                const float lw = 240f, lh = 26f;
                var lx = (vp.X - lw) * 0.5f;
                var ly = vp.Y - 122f;
                var accent = _hitStop ? CT.CrimsonBright : (_couched ? CT.AmberWarn : CT.Muted);
                var txt = _couched ? $"COUCHED LANCE READY  {_speedMps:F1} m/s  (2.25x)" : $"GALLOP CHARGE  {_speedMps:F1} / 10.0 m/s";
                DrawRect(new Rect2(lx, ly, lw, lh), CT.PanelBg);
                DrawRect(new Rect2(lx, ly, lw * Math.Clamp(_speedMps / 14f, 0f, 1f), 3f), accent);
                DrawString(font, new Vector2(lx + 10f, ly + 18f), txt, HorizontalAlignment.Left, lw - 16f, 11, accent);
            }

            if (!string.IsNullOrEmpty(_banner))
            {
                const float tw = 470f, th = 30f;
                var tx = (vp.X - tw) * 0.5f;
                var ty = 104f;
                DrawRect(new Rect2(tx, ty, tw, th), CT.PanelBg);
                DrawRect(new Rect2(tx, ty, tw, th), CT.Crimson, false, 1.4f);
                DrawString(font, new Vector2(tx + 12f, ty + 20f), _banner, HorizontalAlignment.Left, tw - 24f, 11, CT.Bone);
            }
        }
    }
}
