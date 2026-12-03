// Tracks individual changed panes across streamed proxies and player saves.
using System;
using System.Collections.Generic;
using Godot;

namespace Zombera.GodotSpike
{
    public sealed record ShopWindowRepairSave(int BuildingIndex, int WindowIndex, int PlankCount);
    public sealed record WindowChangeSave(int BuildingIndex, int WindowIndex, EnterableWindowState State, int PlankCount, int StoreyLevel = 0);
    public sealed record WorldWindowSave(int Seed, List<WindowChangeSave> Changes);

    public sealed partial class GodotEnterableBuildingSystem
    {
        private readonly Dictionary<(int Building, int Storey, int Window), WindowChangeSave> _windowChanges = new();
        internal long WindowStateRevision { get; private set; }

        private GodotKitBuildingStreamer BuildingKits =>
            (_host?.Subsystems?.WorldBuilder as ZomberaSceneBuilder)?.BuildingKits;

        internal bool TryGetRetainedWindow(int building, int window, out EnterableWindowState state, out int planks)
            => TryGetRetainedWindow(building, 0, window, out state, out planks);

        internal bool TryGetRetainedWindow(int building, int storey, int window, out EnterableWindowState state, out int planks)
        {
            var active = storey == 0 ? _activeByIdx.TryGetValue(building, out var proxy) :
                _upperProxies.TryGetValue((building, storey), out proxy);
            if (active && (uint)window < (uint)proxy.Windows.Count)
            {
                var pane = proxy.Windows[window];
                state = pane.State;
                planks = pane.PlankCount;
                return true;
            }
            if (_windowChanges.TryGetValue((building, storey, window), out var change))
            {
                state = change.State;
                planks = change.PlankCount;
                return true;
            }
            state = EnterableWindowState.Intact;
            planks = 0;
            return false;
        }

        internal int GetDecayWindowBoards(int building, int window) =>
            TryGetRetainedWindow(building, window, out _, out int planks) ? planks : 0;

        internal WorldWindowSave CaptureWindowChanges() =>
            _host?.WorldScene == null ? null : new(_host.WorldScene.Seed, new List<WindowChangeSave>(_windowChanges.Values));

        internal void RestoreWindowChanges(WorldWindowSave saved, ShopWindowRepairSave oldShop = null)
        {
            _windowChanges.Clear();
            var kits = BuildingKits;
            if (saved?.Changes != null && saved.Seed == _host.WorldScene.Seed)
            {
                foreach (var change in saved.Changes) ReadWindowChange(change);
            }
            else if (saved == null && oldShop is { PlankCount: > 0 } &&
                kits?.IsDecayShopPane(oldShop.BuildingIndex, oldShop.WindowIndex) == true)
            {
                ReadWindowChange(new(oldShop.BuildingIndex, oldShop.WindowIndex, EnterableWindowState.Barricaded, oldShop.PlankCount));
            }

            RefreshWindowWeathering();
            if (kits == null || kits.DecayShopSceneIndex < 0) return;
            kits.SetDecayWindowBoards(kits.DecayShopSceneIndex, kits.DecayShopWindowIndex,
                GetDecayWindowBoards(kits.DecayShopSceneIndex, kits.DecayShopWindowIndex));
        }

        private void ReadWindowChange(WindowChangeSave change)
        {
            if (change == null || (uint)change.BuildingIndex >= (uint)_host.WorldScene.Buildings.Count ||
                change.WindowIndex < 0 || change.StoreyLevel < 0 || !Enum.IsDefined(change.State)) return;
            int count = change.State == EnterableWindowState.Barricaded
                ? Math.Clamp(change.PlankCount, 1, EnterableWindowRecord.MaxPlanks) : 0;
            _windowChanges[(change.BuildingIndex, change.StoreyLevel, change.WindowIndex)] = change with { PlankCount = count };
        }

        internal void RefreshWindowWeathering()
        {
            foreach (var proxy in _activeList) ApplyWindowStates(proxy);
            foreach (var proxy in _upperProxies.Values) ApplyWindowStates(proxy);
            WindowStateRevision++;
            _visualsDirty = true;
            InvalidateSightBlockers();
        }

        private void ApplyWindowStates(EnterableBuildingProxy proxy)
        {
            var kits = BuildingKits;
            foreach (var pane in proxy.Windows)
            {
                int b = proxy.BuildingIndex, w = pane.WindowIndex;
                pane.UsesDecayShopVisuals = proxy.StoreyLevel == 0 && proxy.Perimeter?.HasWindowAnchors == true && kits?.IsDecayShopPane(b, w) == true;
                if (_windowChanges.TryGetValue((b, proxy.StoreyLevel, w), out var change))
                    ApplyWindowState(pane, change.State, change.PlankCount);
                else
                    ApplyWindowState(pane, IsWeatheredPane(kits, b, proxy.StoreyLevel, w) ? EnterableWindowState.Smashed : EnterableWindowState.Intact, 0);
            }
        }

        private bool IsWeatheredPane(GodotKitBuildingStreamer kits, int building, int storey, int window)
        {
            if (kits != null) return kits.IsWeatheredWindow(building, storey, window);
            if (storey != 0) return false; // Procedural fallback shells only have a ground floor.
            int seed = _host.WorldScene.Seed;
            float exposure = ZomberaMain.SurfaceExposureForDay(_host.LastFrame?.DayNumber ?? 1);
            float age = GodotKitBuildingStreamer.WorldLotAge(seed, building, exposure);
            return GodotKitBuildingStreamer.WeatheredPaneRoll(seed, building, window, age);
        }

        private static void ApplyWindowState(EnterableWindowRecord pane, EnterableWindowState state, int count)
        {
            pane.State = state;
            pane.PlankCount = count;
            pane.GlassShardDanger = state == EnterableWindowState.Smashed;
            pane.Hp = state switch
            {
                EnterableWindowState.Barricaded => count * EnterableWindowRecord.HpPerPlank,
                EnterableWindowState.Smashed => 0f,
                _ => 50f
            };
        }

        private void RecordWindowChange(EnterableBuildingProxy proxy, EnterableWindowRecord pane)
        {
            int building = proxy.BuildingIndex, window = pane.WindowIndex;
            _windowChanges[(building, proxy.StoreyLevel, window)] = new(building, window, pane.State, pane.PlankCount, proxy.StoreyLevel);
            WindowStateRevision++;
            _visualsDirty = true;
            InvalidateSightBlockers();
            if (proxy.StoreyLevel == 0 && pane.UsesDecayShopVisuals) BuildingKits?.SetDecayWindowBoards(building, window, pane.PlankCount);
        }

        public bool InteractWindow(EnterableBuildingProxy proxy, EnterableWindowRecord win, bool shiftHeld, out string toast)
        {
            if (!CanUseOpening(proxy) || win == null) { toast = ""; return false; }
            if (shiftHeld)
            {
                if (win.PlankCount >= EnterableWindowRecord.MaxPlanks) { toast = "Window already fully barricaded (4/4)"; return true; }
                ApplyWindowState(win, EnterableWindowState.Barricaded, win.PlankCount + 1);
                RecordWindowChange(proxy, win);
                PlayCue("build_place", win.WorldPos); toast = $"Barricaded window ({win.PlankCount}/{EnterableWindowRecord.MaxPlanks} planks)";
                return true;
            }
            if (!win.Operable && win.State == EnterableWindowState.Intact) { toast = "Fixed glazing"; return true; }
            var original = win.State;
            if (win.State == EnterableWindowState.Intact) { win.State = EnterableWindowState.Open; PlayCue("ui_click", win.WorldPos); toast = win.HasExteriorLanding ? "Window opened (climbable)" : "Window opened"; }
            else if (win.State == EnterableWindowState.Open) { win.State = EnterableWindowState.Intact; PlayCue("ui_click", win.WorldPos); toast = "Window closed"; }
            else if (win.State == EnterableWindowState.Smashed && !win.HasExteriorLanding) toast = "No landing outside this window";
            else if (win.State == EnterableWindowState.Smashed) toast = win.GlassShardDanger ? "Climbed through smashed window (glass shard risk!)" : "Climbed through window";
            else toast = $"Window barricaded ({win.PlankCount}/{EnterableWindowRecord.MaxPlanks} planks)";
            if (original != win.State) RecordWindowChange(proxy, win);
            return true;
        }

        public bool SmashWindow(EnterableBuildingProxy proxy, EnterableWindowRecord win, out string toast)
        {
            if (!CanUseOpening(proxy) || win == null || win.State == EnterableWindowState.Smashed) { toast = ""; return false; }
            ApplyWindowState(win, EnterableWindowState.Smashed, 0);
            RecordWindowChange(proxy, win);
            PlayCue("melee_hit", win.WorldPos);
            _host?.OutbreakHeatmap?.TriggerNoiseEvent(win.WorldPos.X, win.WorldPos.Z, 96f, "Window Shatter", stepImmediately: true);
            _host?.Subsystems?.WorldBuilder?.TriggerVfxEvent("glass_shatter", win.WorldPos + Vector3.Up * 1.1f, 1f);
            var wRot = Basis.FromEuler(new Vector3(0f, proxy.YawRad + win.LocalYawRad, 0f));
            var shardOrigin = win.WorldPos + Vector3.Up * (win.SillY + win.HeightM * 0.45f);
            _visuals.SpawnGlassShatterBurst(shardOrigin, wRot * Vector3.Back, win.WidthM, win.WorldPos.Y);
            _noiseEventsEmitted++; toast = "Window smashed! (96 dB noise · glass shards)";
            return true;
        }

        private bool PreferWindowForBoarding(Vector3 playerPos, bool shiftHeld, EnterableWindowRecord window)
        {
            if (!shiftHeld || window == null) return false;
            var door = FindNearestDoor(playerPos, InteractRadiusM, out _);
            return door == null || DistSqXZ(window.WorldPos, playerPos) <= DistSqXZ(door.WorldPos, playerPos);
        }
    }
}
