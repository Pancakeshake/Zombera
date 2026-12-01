// GodotMountedGaitHud.cs — Lane A12 compact Crimson Containment Mounted Gait & Stamina pill HUD.
// Idle-hidden whenever unmounted or QA HUD is suppressed; displays active gait (WALK/TROT/CANTER/GALLOP),
// speed, horse stamina bar, saddlebag kg weight, and [H] dismount control hint (zero per-frame allocs).

using System;
using Godot;
using Zombera.Riding;
using CT = Zombera.GodotSpike.GodotCrimsonTheme;

namespace Zombera.GodotSpike
{
    public sealed class GodotMountedGaitHud
    {
        private static readonly string[] GaitLabels = { "WALK", "TROT", "CANTER", "GALLOP" };
        private static readonly HorseGait[] GaitValues = { HorseGait.Walk, HorseGait.Trot, HorseGait.Canter, HorseGait.Gallop };

        private readonly Label[] _gaitChips = new Label[4];
        private CanvasLayer _layer;
        private PanelContainer _pill;
        private ProgressBar _staminaBar;
        private Label _speedLbl, _bagLbl;
        private StyleBoxFlat _stamNormalFill, _stamLowFill, _chipActive, _chipIdle;

        private HorseGait _lastGait = (HorseGait)255;
        private int _lastSpeedTenth = -1, _lastBagTenth = -1;
        private bool _lastLowStam;

        public bool IsVisible => _layer != null && _layer.Visible;

        public void Initialize(ZomberaMain host)
        {
            if (host == null || _layer != null) return;
            _stamNormalFill = MakeFill(CT.StaminaCol);
            _stamLowFill = MakeFill(CT.Crimson);
            _chipActive = CT.MakeBox(CT.Crimson, CT.CrimsonBright, 1, 2, 7, 2);
            _chipIdle = CT.MakeBox(CT.Obsidian, CT.HairlineSoft, 1, 2, 7, 2);

            _layer = new CanvasLayer { Name = "G37MountedGaitHud", Layer = 3, Visible = false };
            host.AddChild(_layer);

            _pill = new PanelContainer
            {
                Name = "MountedGaitPill",
                AnchorLeft = 0.5f, AnchorRight = 0.5f,
                AnchorTop = 1f, AnchorBottom = 1f,
                OffsetLeft = -236f, OffsetRight = 236f,
                OffsetTop = -172f, OffsetBottom = -120f,
                MouseFilter = Control.MouseFilterEnum.Ignore
            };
            _pill.AddThemeStyleboxOverride("panel", CT.MakeBox(CT.PanelDeep, CT.Crimson, 1, 3, 10, 6));
            _layer.AddChild(_pill);

            var root = new VBoxContainer { MouseFilter = Control.MouseFilterEnum.Ignore };
            root.AddThemeConstantOverride("separation", 4);
            _pill.AddChild(root);

            var topRow = new HBoxContainer { MouseFilter = Control.MouseFilterEnum.Ignore };
            topRow.AddThemeConstantOverride("separation", 5);
            root.AddChild(topRow);
            topRow.AddChild(CT.MakeLabel("MOUNT", 10, CT.CrimsonBright));
            for (var i = 0; i < 4; i++)
            {
                var chip = CT.MakeLabel(GaitLabels[i], 10, CT.Muted, HorizontalAlignment.Center);
                chip.AddThemeStyleboxOverride("normal", _chipIdle);
                topRow.AddChild(chip);
                _gaitChips[i] = chip;
            }
            _speedLbl = CT.MakeLabel("0.0 m/s", 11, CT.Bone, HorizontalAlignment.Right);
            _speedLbl.SizeFlagsHorizontal = Control.SizeFlags.ExpandFill;
            topRow.AddChild(_speedLbl);

            var botRow = new HBoxContainer { MouseFilter = Control.MouseFilterEnum.Ignore };
            botRow.AddThemeConstantOverride("separation", 8);
            root.AddChild(botRow);
            botRow.AddChild(CT.MakeLabel("STA", 10, CT.Muted));

            _staminaBar = new ProgressBar
            {
                MinValue = 0, MaxValue = 100, Value = 100, ShowPercentage = false,
                CustomMinimumSize = new Vector2(138f, 10f),
                MouseFilter = Control.MouseFilterEnum.Ignore
            };
            _staminaBar.AddThemeStyleboxOverride("background", CT.MakeBox(CT.Obsidian, CT.Hairline, 1, 2, 0, 0));
            _staminaBar.AddThemeStyleboxOverride("fill", _stamNormalFill);
            botRow.AddChild(_staminaBar);

            _bagLbl = CT.MakeLabel("BAG 0.0/35kg", 10, CT.Bone);
            botRow.AddChild(_bagLbl);

            var hint = CT.MakeLabel("[Shift/Ctrl] GAIT · [H] DISMOUNT", 10, CT.Muted, HorizontalAlignment.Right);
            hint.SizeFlagsHorizontal = Control.SizeFlags.ExpandFill;
            botRow.AddChild(hint);
        }

        public void Sync(HorseEntity horse, ZomberaMain host)
        {
            if (_layer == null || horse == null) return;
            var suppress = host == null || host.HideHud || host.IsQaHudHidden;
            var show = horse.IsMounted && !suppress;
            if (_layer.Visible != show) _layer.Visible = show;
            if (!show) return;

            if (horse.Gait != _lastGait)
            {
                _lastGait = horse.Gait;
                for (var i = 0; i < 4; i++)
                {
                    var active = GaitValues[i] == horse.Gait;
                    _gaitChips[i].AddThemeStyleboxOverride("normal", active ? _chipActive : _chipIdle);
                    _gaitChips[i].AddThemeColorOverride("font_color", active ? Colors.White : CT.Muted);
                }
            }

            var stam = Math.Clamp(horse.Stamina, 0f, 100f);
            _staminaBar.Value = stam;
            var lowStam = stam < 25f;
            if (lowStam != _lastLowStam)
            {
                _lastLowStam = lowStam;
                _staminaBar.AddThemeStyleboxOverride("fill", lowStam ? _stamLowFill : _stamNormalFill);
            }

            var spdTenth = (int)MathF.Round(horse.Speed * 10f);
            if (spdTenth != _lastSpeedTenth)
            {
                _lastSpeedTenth = spdTenth;
                _speedLbl.Text = $"{spdTenth * 0.1f:F1} m/s";
            }

            var bagTenth = (int)MathF.Round(horse.SaddlebagUsedKg * 10f);
            if (bagTenth != _lastBagTenth)
            {
                _lastBagTenth = bagTenth;
                _bagLbl.Text = $"BAG {bagTenth * 0.1f:F1}/{horse.SaddlebagCapacityKg:F0}kg";
            }
        }

        public void Dispose()
        {
            if (_layer != null && GodotObject.IsInstanceValid(_layer)) _layer.QueueFree();
            _layer = null;
            _pill = null;
            _staminaBar = null;
            _speedLbl = null;
            _bagLbl = null;
        }

        private static StyleBoxFlat MakeFill(Color c) => new()
        {
            BgColor = c,
            CornerRadiusTopLeft = 1, CornerRadiusTopRight = 1,
            CornerRadiusBottomLeft = 1, CornerRadiusBottomRight = 1
        };
    }
}
