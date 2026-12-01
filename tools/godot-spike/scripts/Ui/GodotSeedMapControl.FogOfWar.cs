// GodotSeedMapControl.FogOfWar.cs — Wires G54 128x128 Fog-of-War exploration overlay (OFF by
// default per Crimson Containment spec, toggleable live in [F4] Map) plus pulsing crimson GPS
// waypoint beacon ring synced to G30 Waypoints & G46 Mission objectives.

using System;
using Godot;
using Zombera.GodotSpike.AtlasUiParity;

namespace Zombera.GodotSpike
{
    public sealed partial class GodotSeedMapControl
    {
        private GodotFogOfWarDiscoveryGrid _fogGrid;
        private ImageTexture _fogTex;
        private int _lastFogDiscovered = -1;
        private bool _fogOfWarEnabled;

        public bool FogOfWarEnabled
        {
            get => _fogOfWarEnabled;
            set
            {
                if (_fogOfWarEnabled == value) return;
                _fogOfWarEnabled = value;
                QueueRedraw();
            }
        }

        public float FogExploredPercent => _fogGrid?.DiscoveredPercent ?? 0f;

        public void BindFogOfWar(GodotFogOfWarDiscoveryGrid grid)
        {
            _fogGrid = grid;
            _lastFogDiscovered = -1;
            _fogTex = null;
            QueueRedraw();
        }

        private void DrawFogOfWarOverlay(Rect2 rect)
        {
            if (!_fogOfWarEnabled || _fogGrid == null) return;
            if (_fogTex == null || _fogGrid.DiscoveredCells != _lastFogDiscovered)
            {
                _fogTex = _fogGrid.BuildOverlayTexture();
                _lastFogDiscovered = _fogGrid.DiscoveredCells;
            }
            if (_fogTex != null)
                DrawTextureRect(_fogTex, rect, false, new Color(0.05f, 0.055f, 0.07f, 0.78f));
        }

        private void DrawWaypointPulseBeacon(Rect2 rect)
        {
            if (_waypoints == null || !_waypoints.HasWaypoint) return;
            var wx = Math.Clamp(_waypoints.WorldPos.X / MathF.Max(1f, _worldW), 0.01f, 0.99f);
            var wz = Math.Clamp(_waypoints.WorldPos.Z / MathF.Max(1f, _worldH), 0.01f, 0.99f);
            var pt = NormToScreen(rect, wx, wz);
            var pulse = 0.5f + 0.5f * MathF.Sin(_pulsePhase * 1.4f);
            var outerR = 11f + 9f * pulse;
            var ringCol = new Color(
                GodotCrimsonTheme.CrimsonBright.R,
                GodotCrimsonTheme.CrimsonBright.G,
                GodotCrimsonTheme.CrimsonBright.B,
                0.85f - 0.55f * pulse);
            DrawArc(pt, outerR, 0f, Mathf.Tau, 28, ringCol, 2.2f, true);
        }
    }
}
