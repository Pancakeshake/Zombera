// GodotCoopVisualsAndLockFeedback.cs — Lane A19 pooled 3D co-op ally ground beacon rings,
// overhead co-op ally nameplates/HP bars (idle-hidden in solo & QA mode!), and anti-dupe
// loot container claim lock visual pulse + Crimson HUD toast banner.
// Strict compliance: CastShadow = Off, .SrgbToLinear() inline on ALL MultiMesh SetInstanceColor.

using System;
using Godot;
using CT = Zombera.GodotSpike.GodotCrimsonTheme;

namespace Zombera.GodotSpike.CoopSync
{
    public sealed class GodotCoopVisualsAndLockFeedback : IDisposable
    {
        private const int MaxAllyPeers = WorldSyncCodec.MaxPeersPerPacket;
        private const int MaxLockRings = 8;

        private struct LootLockPulse
        {
            public bool Active, Granted;
            public int ContainerId, OwnerPeerId;
            public Vector3 Pos;
            public float RemainingSec;
        }

        private static readonly Aabb WorldBoundsAabb = new(new Vector3(-20000f, -500f, -20000f), new Vector3(40000f, 3000f, 40000f));
        private static readonly Color ColCoopAllyRing = new(0.22f, 0.86f, 0.72f, 0.92f);
        private static readonly Color ColCoopAllyPulse = new(0.32f, 0.94f, 0.80f, 0.56f);
        private static readonly Color ColLockDenied = new(0.95f, 0.24f, 0.28f, 0.94f);
        private static readonly Color ColLockGranted = new(0.24f, 0.84f, 0.48f, 0.88f);

        private readonly LootLockPulse[] _lockPulses = new LootLockPulse[MaxLockRings];
        private ZomberaMain _host;
        private GodotCoopWorldReplicationService _sync;
        private Node3D _root;
        private MultiMesh _allyRingsMm, _lockRingsMm;
        private CoopAllyHudOverlay _hudOverlay;
        private int _lockCursor;
        private float _animTime, _lockBannerTimer;
        private string _lockBannerText = "";
        private bool _lockBannerDenied;

        public void Initialize(ZomberaMain host, GodotCoopWorldReplicationService sync)
        {
            _host = host;
            _sync = sync;
            if (host == null || _root != null) return;

            _root = new Node3D { Name = "G41CoopSyncVisuals" };
            host.AddChild(_root);
            var ringMesh = new TorusMesh { InnerRadius = 0.54f, OuterRadius = 0.70f, Rings = 20, RingSegments = 8 };
            _allyRingsMm = CreateRingPool("CoopAllyBeaconRingsMM", ringMesh, MaxAllyPeers * 2);
            _lockRingsMm = CreateRingPool("CoopLootLockRingsMM", ringMesh, MaxLockRings);

            _hudOverlay = new CoopAllyHudOverlay();
            var hudLayer = host.GetNodeOrNull<CanvasLayer>("CrimsonContainmentUi");
            if (hudLayer != null) hudLayer.AddChild(_hudOverlay);
            else { var fb = new CanvasLayer { Name = "G41CoopHudLayer", Layer = 5 }; host.AddChild(fb); fb.AddChild(_hudOverlay); }

            if (_sync != null) _sync.LootClaimEvaluated += OnLootClaimEvaluated;
        }

        public void NotifyLootClaimVisual(int containerId, int ownerPeerId, bool granted, Vector3 worldPos)
        {
            _lockPulses[_lockCursor] = new LootLockPulse
            {
                Active = true, Granted = granted, ContainerId = containerId,
                OwnerPeerId = ownerPeerId, Pos = worldPos, RemainingSec = 2.6f
            };
            _lockCursor = (_lockCursor + 1) % MaxLockRings;
            _lockBannerDenied = !granted;
            _lockBannerText = granted
                ? $"LOOT CONTAINER #{containerId} CLAIMED BY PEER #{ownerPeerId}"
                : $"ANTI-DUPE LOCK — CONTAINER #{containerId} HELD BY PEER #{ownerPeerId}";
            _lockBannerTimer = 2.8f;
        }

        public void Tick(float dt)
        {
            if (_root == null || _sync == null) return;
            var step = Math.Clamp(dt, 0f, 0.1f);
            _animTime += step;
            if (_lockBannerTimer > 0f) _lockBannerTimer = MathF.Max(0f, _lockBannerTimer - step);

            var pt = _host?.Subsystems?.GameplaySystem as GodotPlaytestController;
            var hideAll = _host == null || _host.HideHud || _host.IsQaHudHidden || pt?.IsMenuActive == true;
            var hasCoopPeers = _sync.PeerCount > 0 || (_host?.CoopSession?.IsActive == true);
            _root.Visible = !hideAll && (hasCoopPeers || HasActiveLockPulse());

            UpdateAllyRings(hideAll || !hasCoopPeers);
            UpdateLootLockRings(step, hideAll);
            UpdateHudOverlay(hideAll || !hasCoopPeers);
        }

        public void Dispose()
        {
            if (_sync != null) _sync.LootClaimEvaluated -= OnLootClaimEvaluated;
            Array.Clear(_lockPulses, 0, MaxLockRings);
            if (_hudOverlay != null && GodotObject.IsInstanceValid(_hudOverlay)) _hudOverlay.QueueFree();
            if (_root != null && GodotObject.IsInstanceValid(_root)) _root.QueueFree();
            _hudOverlay = null; _root = null; _allyRingsMm = null; _lockRingsMm = null;
        }

        private void OnLootClaimEvaluated(int containerId, int ownerPeerId, bool granted)
        {
            var p = _host?.LastFrame?.Player;
            var x = p?.X ?? _host?.CityCenter.X ?? 0f;
            var z = p?.Z ?? _host?.CityCenter.Y ?? 0f;
            var y = _host?.WorldScene?.Terrain?.Sample(x, z) ?? 0f;
            NotifyLootClaimVisual(containerId, ownerPeerId, granted, new Vector3(x, y, z));
        }

        private bool HasActiveLockPulse()
        {
            for (var i = 0; i < MaxLockRings; i++) if (_lockPulses[i].Active) return true;
            return false;
        }

        private void UpdateAllyRings(bool hidden)
        {
            if (_allyRingsMm == null) return;
            if (hidden || _sync.RenderPeers.Count == 0) { _allyRingsMm.VisibleInstanceCount = 0; return; }

            var vis = 0;
            var pulse = 0.5f + 0.5f * MathF.Sin(_animTime * 4.2f);
            var terrain = _host?.WorldScene?.Terrain;
            foreach (var kv in _sync.RenderPeers)
            {
                if (vis + 2 > MaxAllyPeers * 2) break;
                var rp = kv.Value;
                var y = (terrain?.Sample(rp.PosX, rp.PosZ) ?? 0f) + 0.07f;
                var pos = new Vector3(rp.PosX, y, rp.PosZ);

                _allyRingsMm.SetInstanceTransform(vis, new Transform3D(Basis.FromScale(new Vector3(1.05f, 1f, 1.05f)), pos));
                _allyRingsMm.SetInstanceColor(vis++, ColCoopAllyRing.SrgbToLinear());

                var pSc = 1.12f + pulse * 0.28f;
                var pCol = new Color(ColCoopAllyPulse.R, ColCoopAllyPulse.G, ColCoopAllyPulse.B, (1f - pulse) * 0.62f + 0.14f);
                _allyRingsMm.SetInstanceTransform(vis, new Transform3D(Basis.FromScale(new Vector3(pSc, 1f, pSc)), pos + new Vector3(0f, 0.01f, 0f)));
                _allyRingsMm.SetInstanceColor(vis++, pCol.SrgbToLinear());
            }
            _allyRingsMm.VisibleInstanceCount = vis;
        }

        private void UpdateLootLockRings(float dt, bool hidden)
        {
            if (_lockRingsMm == null) return;
            var vis = 0;
            for (var i = 0; i < MaxLockRings; i++)
            {
                if (!_lockPulses[i].Active) continue;
                _lockPulses[i].RemainingSec -= dt;
                if (_lockPulses[i].RemainingSec <= 0f) { _lockPulses[i].Active = false; continue; }
                if (hidden) continue;

                var t = 1f - Math.Clamp(_lockPulses[i].RemainingSec / 2.6f, 0f, 1f);
                var sc = 0.85f + MathF.Sin(t * MathF.PI * 3f) * 0.14f + t * 0.45f;
                var baseCol = _lockPulses[i].Granted ? ColLockGranted : ColLockDenied;
                var c = new Color(baseCol.R, baseCol.G, baseCol.B, (1f - t * 0.7f) * baseCol.A);
                _lockRingsMm.SetInstanceTransform(vis, new Transform3D(Basis.FromScale(new Vector3(sc, 1f, sc)), _lockPulses[i].Pos + new Vector3(0f, 0.08f, 0f)));
                _lockRingsMm.SetInstanceColor(vis++, c.SrgbToLinear());
            }
            _lockRingsMm.VisibleInstanceCount = vis;
        }

        private void UpdateHudOverlay(bool hidePeers)
        {
            if (_hudOverlay == null) return;
            var showBanner = _lockBannerTimer > 0f && !(_host?.HideHud == true) && !(_host?.IsQaHudHidden == true);
            var showPeers = !hidePeers && _sync.RenderPeers.Count > 0;
            _hudOverlay.Visible = showPeers || showBanner;
            if (!_hudOverlay.Visible) return;

            var cam = _host?.CameraController?.Camera;
            var terrain = _host?.WorldScene?.Terrain;
            _hudOverlay.BeginFrame(showBanner ? _lockBannerText : "", _lockBannerDenied);
            if (showPeers && cam != null)
            {
                foreach (var kv in _sync.RenderPeers)
                {
                    var rp = kv.Value;
                    var worldTop = new Vector3(rp.PosX, (terrain?.Sample(rp.PosX, rp.PosZ) ?? 0f) + 2.15f, rp.PosZ);
                    if (cam.IsPositionBehind(worldTop)) continue;
                    var screen = cam.UnprojectPosition(worldTop);
                    _hudOverlay.AddPeerPlate(screen, rp.PeerId, rp.HealthPct, rp.IsCrouching);
                }
            }
            _hudOverlay.FinishFrame();
        }

        private MultiMesh CreateRingPool(string name, Mesh mesh, int cap)
        {
            var mm = new MultiMesh { TransformFormat = MultiMesh.TransformFormatEnum.Transform3D, UseColors = true, InstanceCount = cap, VisibleInstanceCount = 0, Mesh = mesh };
            RenderingServer.MultimeshSetCustomAabb(mm.GetRid(), WorldBoundsAabb);
            var mat = new StandardMaterial3D
            {
                VertexColorUseAsAlbedo = true, ShadingMode = BaseMaterial3D.ShadingModeEnum.Unshaded,
                Transparency = BaseMaterial3D.TransparencyEnum.Alpha, CullMode = BaseMaterial3D.CullModeEnum.Disabled,
                DepthDrawMode = BaseMaterial3D.DepthDrawModeEnum.Disabled
            };
            _root.AddChild(new MultiMeshInstance3D { Name = name, Multimesh = mm, CustomAabb = WorldBoundsAabb, MaterialOverride = mat, CastShadow = GeometryInstance3D.ShadowCastingSetting.Off });
            return mm;
        }
    }

    internal sealed partial class CoopAllyHudOverlay : Control
    {
        private struct PlateEntry { public Vector2 Screen; public int PeerId; public byte HpPct; public bool Crouching; }
        private readonly PlateEntry[] _plates = new PlateEntry[WorldSyncCodec.MaxPeersPerPacket];
        private int _plateCount;
        private string _banner = "";
        private bool _bannerDenied;

        public CoopAllyHudOverlay()
        {
            Name = "G41CoopAllyHudOverlay";
            MouseFilter = MouseFilterEnum.Ignore;
            SetAnchorsPreset(LayoutPreset.FullRect);
            Visible = false;
        }

        public void BeginFrame(string banner, bool denied) { _plateCount = 0; _banner = banner ?? ""; _bannerDenied = denied; }

        public void AddPeerPlate(Vector2 screen, int peerId, byte hpPct, bool crouching)
        {
            if (_plateCount >= _plates.Length) return;
            _plates[_plateCount++] = new PlateEntry { Screen = screen, PeerId = peerId, HpPct = hpPct, Crouching = crouching };
        }

        public void FinishFrame() => QueueRedraw();

        public override void _Draw()
        {
            var font = ThemeDB.FallbackFont;
            if (font == null) return;

            for (var i = 0; i < _plateCount; i++)
            {
                var p = _plates[i];
                const float w = 96f, h = 26f;
                var rx = p.Screen.X - w * 0.5f;
                var ry = p.Screen.Y - h;
                var accent = new Color(0.22f, 0.86f, 0.72f);
                DrawRect(new Rect2(rx, ry, w, h), CT.PanelBg);
                DrawRect(new Rect2(rx, ry, w, h), accent, false, 1.1f);
                var label = p.Crouching ? $"ALLY P{p.PeerId} [C]" : $"ALLY P{p.PeerId}";
                DrawString(font, new Vector2(rx + 6f, ry + 13f), label, HorizontalAlignment.Left, w - 12f, 10, CT.Bone);
                var hpFrac = Math.Clamp(p.HpPct / 100f, 0f, 1f);
                DrawRect(new Rect2(rx + 6f, ry + 18f, w - 12f, 4f), new Color(0.12f, 0.12f, 0.14f, 0.9f));
                DrawRect(new Rect2(rx + 6f, ry + 18f, (w - 12f) * hpFrac, 4f), CT.HpGood);
            }

            if (!string.IsNullOrEmpty(_banner))
            {
                var vp = GetViewportRect().Size;
                const float bw = 420f, bh = 28f;
                var bx = (vp.X - bw) * 0.5f;
                var by = 140f;
                var accent = _bannerDenied ? CT.CrimsonBright : CT.HpGood;
                DrawRect(new Rect2(bx, by, bw, bh), CT.PanelBg);
                DrawRect(new Rect2(bx, by, 4f, bh), accent);
                DrawRect(new Rect2(bx, by, bw, bh), accent, false, 1.2f);
                DrawString(font, new Vector2(bx + 12f, by + 19f), _banner, HorizontalAlignment.Left, bw - 20f, 11, CT.Bone);
            }
        }
    }
}
