// GodotTraversalAndVehicleModsSystem.VisualsAndHud.cs — Lane A8 / G51 3D traversal link props
// (grounded fences, window sills, real GLB/procedural ladders, smooth vault/climb arc dust trail),
// live player vault/climb visual driver, and Crimson-styled interactive Vehicle Hotwiring HUD overlay.
// Strict compliance: CastShadow = Off, .SrgbToLinear() inline on ALL MultiMesh SetInstanceColor calls.

using System;
using Godot;
using CT = Zombera.GodotSpike.GodotCrimsonTheme;

namespace Zombera.GodotSpike
{
    public sealed partial class GodotTraversalAndVehicleModsSystem
    {
        private const int TraversalLinkPropCap = 48;
        private const int TraversalArcMarkerCap = 16;
        private static readonly string[] LadderGlbCandidates = { "ladders/sm_ladder01.glb", "ladders/sm_ladder03unfolded.glb" };
        private static readonly Color ColFenceTimber = new(0.46f, 0.34f, 0.22f);
        private static readonly Color ColWindowFrame = new(0.32f, 0.35f, 0.38f);
        private static readonly Color ColLadderSteel = new(0.62f, 0.65f, 0.68f);
        private static readonly Color ColVaultArcDust = new(0.92f, 0.86f, 0.72f, 0.68f);

        private MultiMesh _linkPropMm;
        private MultiMesh _realLadderMm;
        private MultiMesh _arcTrailMm;
        private Aabb _realLadderBounds;
        private HotwireMinigameOverlay _hotwireHud;
        private bool _linkVisualsDirty;

        public bool HotwireHudReady => _hotwireHud != null;

        private void InitializeTraversalAndHotwireVisuals()
        {
            if (_root == null || _host == null) return;
            _linkPropMm = BuildVisualPool("TraversalLinkProps", TraversalLinkPropCap, 0.78f, 0.22f, false);
            _arcTrailMm = BuildVisualPool("TraversalVaultArcTrail", TraversalArcMarkerCap, 1.0f, 0f, true);

            var ladderGlb = GodotPackGlbCache.TryLoadFirstExisting("urban-packs", LadderGlbCandidates, _host.AssetPaths);
            if (ladderGlb.HasValue)
            {
                _realLadderBounds = ladderGlb.Value.Bounds;
                _realLadderMm = GodotPackGlbCache.CreateGroundedBatch(_root, "TraversalLaddersGlb", ladderGlb.Value, 16, out _);
            }

            _hotwireHud = new HotwireMinigameOverlay();
            var hudLayer = _host.GetNodeOrNull<CanvasLayer>("CrimsonContainmentUi");
            if (hudLayer != null) hudLayer.AddChild(_hotwireHud);
            else { var fb = new CanvasLayer { Name = "G51HotwireHudLayer", Layer = 5 }; _host.AddChild(fb); fb.AddChild(_hotwireHud); }
            _linkVisualsDirty = true;
        }

        private void DisposeTraversalAndHotwireVisuals()
        {
            if (_hotwireHud != null && GodotObject.IsInstanceValid(_hotwireHud)) _hotwireHud.QueueFree();
            _hotwireHud = null;
            _linkPropMm = null;
            _realLadderMm = null;
            _arcTrailMm = null;
        }

        private void SyncLiveTraversalAndHotwireVisuals(float dt)
        {
            if (_linkVisualsDirty && _linkPropMm != null) RebuildLinkVisuals();
            SyncLivePlayerTraversalVisual();
            SyncHotwireHudOverlay(dt);
        }

        private void SyncLivePlayerTraversalVisual()
        {
            if (_arcTrailMm == null) return;
            if (!_activeTraversals.TryGetValue("player", out var st) || st == null)
            {
                if (_arcTrailMm.VisibleInstanceCount != 0) _arcTrailMm.VisibleInstanceCount = 0;
                return;
            }

            var playerNode = _host?.Subsystems?.ActorSystem?.PlayerRoot;
            if (playerNode != null && GodotObject.IsInstanceValid(playerNode))
                playerNode.GlobalPosition = st.CurrentPos;

            var vis = 0;
            var tNow = st.Progress01;
            for (var i = 0; i < 6 && vis < TraversalArcMarkerCap; i++)
            {
                var sampleT = Math.Clamp(tNow - i * 0.08f, 0f, 1f);
                var pt = EvaluateTraversalPositionAt(st, sampleT);
                var sc = Math.Clamp(0.24f - i * 0.03f, 0.06f, 0.24f);
                var col = new Color(ColVaultArcDust.R, ColVaultArcDust.G, ColVaultArcDust.B, (1f - i / 6f) * 0.65f);
                _arcTrailMm.SetInstanceTransform(vis, new Transform3D(Basis.FromScale(new Vector3(sc, sc * 0.65f, sc)), pt + new Vector3(0f, 0.12f, 0f)));
                _arcTrailMm.SetInstanceColor(vis++, col.SrgbToLinear());
            }
            _arcTrailMm.VisibleInstanceCount = vis;
        }

        private void SyncHotwireHudOverlay(float dt)
        {
            if (_hotwireHud == null) return;
            VehicleHotwireState active = null;
            foreach (var kv in _vehicles)
                if (kv.Value.Session.IsRunning) { active = kv.Value; break; }

            var pt = _host?.Subsystems?.GameplaySystem as GodotPlaytestController;
            var blocked = _host == null || _host.IsQaHudHidden || !_host.IsHudVisible || pt?.IsMenuActive == true;
            if (active == null || blocked) { _hotwireHud.Visible = false; return; }

            var remSec = MathF.Max(0f, active.HotwireDurationSec * (1f - active.HotwireProgress));
            var sweetWave = 0.5f + 0.5f * MathF.Sin(_simClockSec * 4.2f);
            _hotwireHud.UpdateState(active.VehicleId, active.MechanicsSkill, active.HotwireProgress, remSec,
                active.AlarmTriggered, active.LastAlarmChance, sweetWave, dt);
            _hotwireHud.Visible = true;
        }

        private void RebuildLinkVisuals()
        {
            _linkVisualsDirty = false;
            int pc = 0, lc = 0;
            foreach (var kv in _linksById)
            {
                var link = kv.Value;
                if (link.Kind == TraversalLinkKind.LadderClimb)
                {
                    if (_realLadderMm != null && lc < 16)
                    {
                        var sc = GodotPackGlbCache.ComputeUniformHeightScale(_realLadderBounds, link.HeightM);
                        _realLadderMm.SetInstanceTransform(lc++, new Transform3D(Basis.FromScale(sc), link.Start));
                    }
                    else if (pc + 2 <= TraversalLinkPropCap)
                    {
                        var h = link.HeightM;
                        EmitLinkBox(ref pc, link.Start + new Vector3(-0.22f, h * 0.5f, 0f), new Vector3(0.06f, h, 0.06f), Basis.Identity, ColLadderSteel);
                        EmitLinkBox(ref pc, link.Start + new Vector3(0.22f, h * 0.5f, 0f), new Vector3(0.06f, h, 0.06f), Basis.Identity, ColLadderSteel);
                    }
                    continue;
                }

                if (pc >= TraversalLinkPropCap) continue;
                var across = link.End - link.Start; across.Y = 0f;
                var yaw = across.LengthSquared() > 1e-4f ? MathF.Atan2(across.X, across.Z) : 0f;
                var rot = Basis.FromEuler(new Vector3(0f, yaw, 0f));
                var mid = link.Midpoint;
                var col = link.Kind == TraversalLinkKind.FenceVault ? ColFenceTimber : ColWindowFrame;
                var size = link.Kind == TraversalLinkKind.FenceVault
                    ? new Vector3(1.85f, link.HeightM, 0.14f)
                    : new Vector3(1.35f, 0.16f, 0.28f);
                var yOff = link.Kind == TraversalLinkKind.FenceVault ? link.HeightM * 0.5f : link.HeightM;
                EmitLinkBox(ref pc, new Vector3(mid.X, mid.Y + yOff, mid.Z), size, rot, col);
            }
            _linkPropMm.VisibleInstanceCount = pc;
            if (_realLadderMm != null) _realLadderMm.VisibleInstanceCount = lc;
        }

        private void EmitLinkBox(ref int idx, Vector3 pos, Vector3 scale, Basis rot, Color col)
        {
            if (idx >= TraversalLinkPropCap) return;
            _linkPropMm.SetInstanceTransform(idx, new Transform3D(rot * Basis.FromScale(scale), pos));
            _linkPropMm.SetInstanceColor(idx++, col.SrgbToLinear());
        }

        private MultiMesh BuildVisualPool(string name, int cap, float rough, float metallic, bool additiveUnshaded)
        {
            var mm = new MultiMesh { TransformFormat = MultiMesh.TransformFormatEnum.Transform3D, UseColors = true, InstanceCount = cap, VisibleInstanceCount = 0, Mesh = new BoxMesh { Size = Vector3.One } };
            var mat = new StandardMaterial3D { VertexColorUseAsAlbedo = true, Roughness = rough, Metallic = metallic };
            if (additiveUnshaded)
            {
                mat.ShadingMode = BaseMaterial3D.ShadingModeEnum.Unshaded;
                mat.Transparency = BaseMaterial3D.TransparencyEnum.Alpha;
                mat.BlendMode = BaseMaterial3D.BlendModeEnum.Add;
                mat.DepthDrawMode = BaseMaterial3D.DepthDrawModeEnum.Disabled;
            }
            _root.AddChild(new MultiMeshInstance3D { Name = name, Multimesh = mm, MaterialOverride = mat, CastShadow = GeometryInstance3D.ShadowCastingSetting.Off });
            return mm;
        }
    }

    internal sealed partial class HotwireMinigameOverlay : Control
    {
        private string _lastRawVehId = "";
        private string _titleText = "HOTWIRE IGNITION  [VEHICLE]";
        private string _statusText = "MECH LV 1  |  ALARM 0%";
        private string _footerText = "[H] SPLICE SURGE IN GREEN   0%  (0.0s)";
        private int _lastSkill = -1, _lastAlarmPct = -1, _lastPct = -1, _lastTenthsSec = -1;
        private bool _lastAlarmTriggered;
        private float _progress01, _sweetWave, _sparkClock;
        private bool _alarmTriggered;

        public HotwireMinigameOverlay()
        {
            Name = "G51HotwireMinigameOverlay";
            MouseFilter = MouseFilterEnum.Ignore;
            SetAnchorsPreset(LayoutPreset.FullRect);
            Visible = false;
        }

        public void UpdateState(
            string vehId, int mechSkill, float progress01, float remainSec,
            bool alarmTriggered, float alarmChance, float sweetWave, float dt)
        {
            _progress01 = Math.Clamp(progress01, 0f, 1f);
            _alarmTriggered = alarmTriggered;
            _sweetWave = Math.Clamp(sweetWave, 0f, 1f);
            _sparkClock += dt;

            string safeId = string.IsNullOrWhiteSpace(vehId) ? "VEHICLE" : vehId;
            if (!string.Equals(_lastRawVehId, safeId, StringComparison.Ordinal))
            {
                _lastRawVehId = safeId;
                _titleText = $"HOTWIRE IGNITION  [{safeId.ToUpperInvariant()}]";
            }

            int alarmPct = (int)MathF.Round(Math.Clamp(alarmChance, 0f, 1f) * 100f);
            if (_lastSkill != mechSkill || _lastAlarmPct != alarmPct || _lastAlarmTriggered != alarmTriggered)
            {
                _lastSkill = mechSkill;
                _lastAlarmPct = alarmPct;
                _lastAlarmTriggered = alarmTriggered;
                _statusText = alarmTriggered ? "ALARM TRIGGERED!" : $"MECH LV {mechSkill}  |  ALARM {alarmPct}%";
            }

            int pct = (int)MathF.Round(_progress01 * 100f);
            int tenths = (int)MathF.Round(MathF.Max(0f, remainSec) * 10f);
            if (_lastPct != pct || _lastTenthsSec != tenths)
            {
                _lastPct = pct;
                _lastTenthsSec = tenths;
                _footerText = $"[H] SPLICE SURGE IN GREEN   {pct}%  ({tenths * 0.1f:F1}s)";
            }
            QueueRedraw();
        }

        public override void _Draw()
        {
            var vp = GetViewportRect().Size;
            const float w = 340f, h = 114f;
            var x = (vp.X - w) * 0.5f;
            var y = vp.Y * 0.68f;
            var panel = new Rect2(x, y, w, h);

            DrawRect(panel, CT.PanelBg);
            DrawRect(panel, _alarmTriggered ? CT.CrimsonBright : CT.Crimson, false, 1.8f);
            DrawRect(new Rect2(x, y, w, 4f), _alarmTriggered ? CT.CrimsonBright : CT.Crimson);

            var font = ThemeDB.FallbackFont;
            if (font != null)
            {
                DrawString(font, new Vector2(x + 12f, y + 24f), _titleText, HorizontalAlignment.Left, w - 24f, 13, CT.Bone);
                DrawString(font, new Vector2(x + 12f, y + 42f), _statusText, HorizontalAlignment.Left, w - 24f, 11, _alarmTriggered ? CT.CrimsonBright : CT.AmberWarn);
            }

            // Wire-splice copper leads + moving spark sweet-spot strip
            var wireBar = new Rect2(x + 12f, y + 52f, w - 24f, 14f);
            DrawRect(wireBar, new Color(0.10f, 0.10f, 0.12f, 0.95f));
            DrawRect(new Rect2(wireBar.Position.X + wireBar.Size.X * 0.38f, wireBar.Position.Y, wireBar.Size.X * 0.24f, wireBar.Size.Y), new Color(0.18f, 0.62f, 0.32f, 0.65f));
            DrawLine(new Vector2(wireBar.Position.X + 4f, wireBar.Position.Y + 7f), new Vector2(wireBar.Position.X + wireBar.Size.X * 0.45f, wireBar.Position.Y + 7f), CT.Crimson, 2.2f);
            DrawLine(new Vector2(wireBar.Position.X + wireBar.Size.X * 0.55f, wireBar.Position.Y + 7f), new Vector2(wireBar.End.X - 4f, wireBar.Position.Y + 7f), CT.AmberWarn, 2.2f);
            var cursorX = wireBar.Position.X + wireBar.Size.X * _sweetWave;
            var sparkR = 3.5f + 1.5f * MathF.Sin(_sparkClock * 24f);
            DrawCircle(new Vector2(cursorX, wireBar.Position.Y + 7f), sparkR, new Color(1.0f, 0.92f, 0.45f));

            // Smooth Crimson ignition progress bar
            var progBar = new Rect2(x + 12f, y + 74f, w - 24f, 12f);
            DrawRect(progBar, new Color(0.12f, 0.12f, 0.14f, 0.95f));
            DrawRect(new Rect2(progBar.Position, new Vector2(progBar.Size.X * _progress01, progBar.Size.Y)), CT.CrimsonBright);
            DrawRect(progBar, CT.Hairline, false, 1.0f);

            if (font != null)
                DrawString(font, new Vector2(x + 12f, y + 103f), _footerText, HorizontalAlignment.Left, w - 24f, 11, CT.Bone);
        }
    }
}
