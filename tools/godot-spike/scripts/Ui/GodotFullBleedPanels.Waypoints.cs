// GodotFullBleedPanels.Waypoints.cs — Milestone G30 [F4] World Map Waypoint sidebar controls:
// RALLY SQUAD TO WAYPOINT, QUICK-TRAVEL (DEV), CLEAR WAYPOINT, quick G29/G23 landmark target chips,
// and live GPS distance/bearing intel formatting.

using System;
using System.Text;
using Godot;
using ZomberaOrchHub.WorldSim;
using CT = Zombera.GodotSpike.GodotCrimsonTheme;

namespace Zombera.GodotSpike
{
    public sealed partial class GodotFullBleedPanels
    {
        private static readonly (string Label, string PresetKey)[] QuickNavPresets =
        {
            ("NEAREST PORT", "port"),
            ("RAIL STATION", "rail"),
            ("BRIDGE/TUNNEL", "bridge"),
            ("SAFEHOUSE", "safehouse")
        };

        private Button _wpRallyBtn, _wpClearBtn, _wpQuickTravelBtn;

        private void BuildWaypointSidebarControls(VBoxContainer rightCol)
        {
            rightCol.AddChild(CT.MakeHairline());
            rightCol.AddChild(CT.MakeLabel("GPS WAYPOINT NAVIGATION", 11, CT.CrimsonBright));

            _wpRallyBtn = CT.MakeCompactButton("RALLY SQUAD TO WAYPOINT", true, 11, 28);
            _wpRallyBtn.SizeFlagsHorizontal = SizeFlags.ExpandFill;
            _wpRallyBtn.Pressed += OnRallyToWaypointPressed;
            rightCol.AddChild(_wpRallyBtn);

            var row = new HBoxContainer();
            row.AddThemeConstantOverride("separation", 6);
            _wpQuickTravelBtn = CT.MakeCompactButton("QUICK-TRAVEL (DEV)", false, 10, 26);
            _wpQuickTravelBtn.SizeFlagsHorizontal = SizeFlags.ExpandFill;
            _wpQuickTravelBtn.Pressed += OnQuickTravelPressed;
            _wpClearBtn = CT.MakeCompactButton("CLEAR WP", false, 10, 26);
            _wpClearBtn.Pressed += OnClearWaypointPressed;
            row.AddChild(_wpQuickTravelBtn);
            row.AddChild(_wpClearBtn);
            rightCol.AddChild(row);

            rightCol.AddChild(CT.MakeLabel("QUICK PLOT TARGETS", 10, CT.Muted));
            var grid = new GridContainer { Columns = 2 };
            grid.AddThemeConstantOverride("h_separation", 5);
            grid.AddThemeConstantOverride("v_separation", 5);
            for (var i = 0; i < QuickNavPresets.Length; i++)
            {
                var preset = QuickNavPresets[i];
                var b = CT.MakeCompactButton(preset.Label, false, 10, 24);
                b.SizeFlagsHorizontal = SizeFlags.ExpandFill;
                b.Pressed += () => OnQuickNavPresetPressed(preset.PresetKey, preset.Label);
                grid.AddChild(b);
            }
            rightCol.AddChild(grid);
        }

        private void WireSeedMapWaypointEvents()
        {
            if (_seedMap == null) return;
            _seedMap.EnableWaypointClick = true;
            _seedMap.WaypointClicked += (worldXZ, lbl, cat) =>
            {
                _pinInfo = $"{lbl} ({cat})";
                StatusToastRequested?.Invoke($"GPS Waypoint set: {lbl} ({cat})");
                _seedMap.QueueRedraw();
            };
        }

        private void OnSiteIndexClicked(string siteName)
        {
            if (_seedMap == null) return;
            _seedMap.SelectSiteByName(siteName, true);
            var wp = _liveHost?.Waypoints;
            if (wp == null) return;
            var sites = _seedMap.Sites;
            for (var i = 0; i < sites.Count; i++)
            {
                if (!sites[i].Name.Equals(siteName, StringComparison.OrdinalIgnoreCase)) continue;
                wp.SetWaypointXZ(sites[i].NormX * _seedMap.WorldWidthM, sites[i].NormZ * _seedMap.WorldHeightM, sites[i].Name, sites[i].Type);
                _pinInfo = $"{sites[i].Name} ({sites[i].Type})";
                _seedMap.QueueRedraw();
                break;
            }
        }

        private void OnRallyToWaypointPressed()
        {
            var wp = _liveHost?.Waypoints;
            if (wp == null) return;
            wp.RallySquadToWaypoint(out var toast);
            StatusToastRequested?.Invoke(toast);
        }

        private void OnQuickTravelPressed()
        {
            var wp = _liveHost?.Waypoints;
            if (wp == null) return;
            if (wp.QuickTravelToWaypoint(out var toast))
            {
                StatusToastRequested?.Invoke(toast);
                SyncLiveWorldMapMarkers(_liveHost?.LastFrame);
            }
            else StatusToastRequested?.Invoke(toast);
        }

        private void OnClearWaypointPressed()
        {
            _liveHost?.Waypoints?.ClearWaypoint();
            StatusToastRequested?.Invoke("GPS Waypoint cleared");
            _seedMap?.QueueRedraw();
        }

        private void OnQuickNavPresetPressed(string presetKey, string label)
        {
            var wp = _liveHost?.Waypoints;
            if (wp == null) return;
            var p = _liveHost.LastFrame?.Player;
            var fromXZ = p != null ? new Vector2(p.X, p.Z) : _liveHost.CityCenter;
            if (wp.TrySelectPreset(presetKey, fromXZ, out var chosen))
            {
                _pinInfo = $"{chosen.Label} ({chosen.Category})";
                StatusToastRequested?.Invoke($"GPS plotted -> {chosen.Label} ({GodotWaypointSystem.FormatDistance(wp.ComputeDistanceMetersXZ(fromXZ))})");
                _seedMap?.QueueRedraw();
            }
            else StatusToastRequested?.Invoke($"No {label.ToLowerInvariant()} available in current world");
        }

        private void AppendWaypointIntel(StringBuilder sb, GameSimFrame frame)
        {
            var wp = _liveHost?.Waypoints;
            var has = wp is { HasWaypoint: true };
            if (_wpRallyBtn != null) _wpRallyBtn.Disabled = !has;
            if (_wpQuickTravelBtn != null) _wpQuickTravelBtn.Disabled = !has;
            if (_wpClearBtn != null) _wpClearBtn.Disabled = !has;

            if (!has)
            {
                sb.AppendLine("GPS: Click map or preset to plot waypoint");
                return;
            }
            var origin = frame?.Player != null ? new Vector2(frame.Player.X, frame.Player.Z) : (_liveHost?.CityCenter ?? Vector2.Zero);
            var dist = GodotWaypointSystem.FormatDistance(wp.ComputeDistanceMetersXZ(origin));
            var brg = Mathf.RoundToInt(wp.ComputeBearingDegXZ(origin)) % 360;
            sb.AppendLine($"GPS: ◆ {wp.Label} ({wp.Category})");
            sb.AppendLine($"DIST: {dist}  ·  BRG: {brg:000}°");
        }
    }
}
