// ZomberaHud.cs — Crimson Containment styled Control HUD showing live Godot 4 + WorldSim
// telemetry and interactive controls for time-of-day, weather, outbreak, and horde stress test.

using System;
using Godot;
using ZomberaOrchHub.WorldSim;

namespace Zombera.GodotSpike
{
    internal sealed partial class DevHudHotkeyNode : Node
    {
        private Action _onToggle;
        public void Bind(Action onToggle) => _onToggle = onToggle;
        public override void _UnhandledKeyInput(InputEvent @event)
        {
            if (@event is not InputEventKey k || !k.Pressed || k.Echo) return;
            if (k.Keycode == Key.F3 && (k.ShiftPressed || k.CtrlPressed || k.AltPressed))
                _onToggle?.Invoke();
        }
    }

    public sealed class ZomberaHud
    {
        private CanvasLayer _layer;
        private Label _statsLabel;
        private Label _statusLabel;
        private Button _weatherBtn;
        private Button _hordeBtn;
        private Button _gfxBtn;
        private Button _pauseBtn;
        private bool _devHudEnabled;
        private bool _requestedVisible;

        public bool IsDevHudEnabled => _devHudEnabled;

        public event Action<float> TimeOfDayChanged;
        public event Action<float> OutbreakChanged;
        public event Action WeatherCycled;
        public event Action HordeStressToggled;
        public event Action GraphicsPresetToggled;
        public event Action PauseToggled;
        public event Action JumpCityPressed;

        public void SetVisible(bool visible)
        {
            _requestedVisible = visible;
            ApplyVisibility();
        }

        public void SetDevHudEnabled(bool enabled)
        {
            _devHudEnabled = enabled;
            ApplyVisibility();
        }

        public void ToggleDevHud()
        {
            _devHudEnabled = !_devHudEnabled;
            ApplyVisibility();
        }

        private void ApplyVisibility()
        {
            if (_layer != null && GodotObject.IsInstanceValid(_layer))
                _layer.Visible = _requestedVisible && _devHudEnabled;
        }

        private static bool HasShowDevHudFlag()
        {
            return ContainsDevHudArg(OS.GetCmdlineArgs()) || ContainsDevHudArg(OS.GetCmdlineUserArgs());
        }

        private static bool ContainsDevHudArg(string[] args)
        {
            if (args == null) return false;
            for (var i = 0; i < args.Length; i++)
                if (string.Equals(args[i], "--show-dev-hud", StringComparison.OrdinalIgnoreCase)) return true;
            return false;
        }

        public void Initialize(Node parent, string seedLabel, bool playerGlbLoaded)
        {
            _devHudEnabled = HasShowDevHudFlag();
            _requestedVisible = _devHudEnabled;
            _layer = new CanvasLayer { Name = "CrimsonHud", Visible = _requestedVisible && _devHudEnabled };
            var layer = _layer;
            parent.AddChild(layer);
            var hotkeyNode = new DevHudHotkeyNode { Name = "DevHudHotkeyNode" };
            hotkeyNode.Bind(ToggleDevHud);
            layer.AddChild(hotkeyNode);

            var panel = new PanelContainer
            {
                Position = new Vector2(14, 14),
                CustomMinimumSize = new Vector2(360, 0)
            };
            panel.AddThemeStyleboxOverride("panel", CreateCrimsonPanelStyle());
            layer.AddChild(panel);

            var box = new VBoxContainer();
            box.AddThemeConstantOverride("separation", 6);
            panel.AddChild(box);

            var title = new Label
            {
                Text = $"ZOMBERA // GODOT 4.7 FORWARD+ ({seedLabel})",
                Modulate = new Color(0.95f, 0.25f, 0.28f)
            };
            box.AddChild(title);

            _statsLabel = new Label { Text = "Loading Zombera.Sim + WorldSim..." };
            _statsLabel.AddThemeFontSizeOverride("font_size", 13);
            box.AddChild(_statsLabel);

            _statusLabel = new Label
            {
                Text = playerGlbLoaded
                    ? "Player GLB: loaded | LMB: Move Player | RMB: Orbit | WASD: Pan"
                    : "Player: fallback capsule | LMB: Move Player | RMB: Orbit | WASD: Pan",
                Modulate = new Color(0.76f, 0.80f, 0.85f)
            };
            _statusLabel.AddThemeFontSizeOverride("font_size", 12);
            box.AddChild(_statusLabel);

            AddSlider(box, "Time of Day (h)", 0f, 23.9f, 10.5f, 0.1f, v => TimeOfDayChanged?.Invoke(v));
            AddSlider(box, "Outbreak %", 0f, 1f, 0.18f, 0.02f, v => OutbreakChanged?.Invoke(v));

            var row1 = new HBoxContainer();
            row1.AddThemeConstantOverride("separation", 6);
            box.AddChild(row1);

            _weatherBtn = CreateBtn("Weather: Clear", () => WeatherCycled?.Invoke());
            _hordeBtn = CreateBtn("+260 Horde: OFF", () => HordeStressToggled?.Invoke());
            row1.AddChild(_weatherBtn);
            row1.AddChild(_hordeBtn);

            var row2 = new HBoxContainer();
            row2.AddThemeConstantOverride("separation", 6);
            box.AddChild(row2);

            _gfxBtn = CreateBtn("GFX: High (F+)", () => GraphicsPresetToggled?.Invoke());
            _pauseBtn = CreateBtn("Sim: Running", () => PauseToggled?.Invoke());
            var jumpBtn = CreateBtn("City Center", () => JumpCityPressed?.Invoke());
            row2.AddChild(_gfxBtn);
            row2.AddChild(_pauseBtn);
            row2.AddChild(jumpBtn);
        }

        public void UpdateTelemetry(
            GameSimFrame frame, int buildings, int roadTris, int extraHorde,
            WeatherPreset weather, bool highGfx, bool paused, double smoothedFps = 0.0)
        {
            // Hide the top-left mini-strip behind any full-bleed panel; restore it when they close.
            if (_layer != null)
                _layer.Visible = _requestedVisible && _devHudEnabled && !GodotNpcDialogueOverlay.AnyFullBleedPanelOpen;
            if (_statsLabel == null || _layer == null || !_layer.Visible) return;
            var fps = smoothedFps > 1.0 ? smoothedFps : Engine.GetFramesPerSecond();
            var frameMs = fps > 0.1 ? 1000.0 / fps : 0.0;
            var cars = frame?.Cars?.Count ?? 0;
            var peds = frame?.Pedestrians?.Count ?? 0;
            var zoms = (frame?.Zombies?.Count ?? 0) + extraHorde;
            var squad = frame?.Squad?.Count ?? 0;
            var stepMs = frame?.StepMs ?? 0.0;
            var clock = frame?.ClockText ?? "08:30";
            var day = frame?.DayNumber ?? 1;
            var phase = frame?.OutbreakPhase ?? "incipient";

            _statsLabel.Text =
                $"FPS: {fps:F0} ({frameMs:F1} ms)  |  In-Process Sim: {stepMs:F2} ms\n" +
                $"Day {day} {clock}  |  Outbreak: {phase}\n" +
                $"Cars: {cars}  Peds: {peds}  Zombies: {zoms}  Squad: {squad}\n" +
                $"World: {buildings} buildings  |  {roadTris:N0} road tris";

            if (_weatherBtn != null) _weatherBtn.Text = $"Weather: {weather}";
            if (_hordeBtn != null) _hordeBtn.Text = extraHorde > 0 ? $"+{extraHorde} Horde: ON" : "+260 Horde: OFF";
            if (_gfxBtn != null) _gfxBtn.Text = highGfx ? "GFX: High (F+)" : "GFX: Medium";
            if (_pauseBtn != null) _pauseBtn.Text = paused ? "Sim: Paused" : "Sim: Running";
        }

        private static void AddSlider(VBoxContainer parent, string label, float min, float max, float initial, float step, Action<float> onChange)
        {
            var row = new HBoxContainer();
            row.AddThemeConstantOverride("separation", 8);
            var lbl = new Label { Text = label, CustomMinimumSize = new Vector2(115, 0) };
            lbl.AddThemeFontSizeOverride("font_size", 12);
            var slider = new HSlider
            {
                MinValue = min,
                MaxValue = max,
                Value = initial,
                Step = step,
                SizeFlagsHorizontal = Control.SizeFlags.ExpandFill
            };
            slider.ValueChanged += v => onChange((float)v);
            row.AddChild(lbl);
            row.AddChild(slider);
            parent.AddChild(row);
        }

        private static Button CreateBtn(string text, Action onPress)
        {
            var btn = new Button
            {
                Text = text,
                SizeFlagsHorizontal = Control.SizeFlags.ExpandFill
            };
            btn.Pressed += onPress;
            return btn;
        }

        private static StyleBoxFlat CreateCrimsonPanelStyle()
        {
            return new StyleBoxFlat
            {
                BgColor = new Color(0.06f, 0.07f, 0.09f, 0.86f),
                BorderColor = new Color(0.75f, 0.16f, 0.20f, 0.90f),
                BorderWidthLeft = 2,
                BorderWidthTop = 2,
                BorderWidthRight = 2,
                BorderWidthBottom = 2,
                CornerRadiusTopLeft = 4,
                CornerRadiusTopRight = 4,
                CornerRadiusBottomLeft = 4,
                CornerRadiusBottomRight = 4,
                ContentMarginLeft = 12,
                ContentMarginRight = 12,
                ContentMarginTop = 10,
                ContentMarginBottom = 10
            };
        }
    }
}
