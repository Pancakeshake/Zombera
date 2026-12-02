// GodotMedicalSilhouetteControl.cs — Milestone G44 (Lane A9): Interactive vector-drawn Crimson
// Containment 6-zone tactical body silhouette (Head, Torso, L.Arm, R.Arm, L.Leg, R.Leg) with live
// Bleeding, Fracture, Burn, and Bite-Infection visual status + click-to-select zone targeting.

using System;
using Godot;

namespace Zombera.GodotSpike
{
    public sealed partial class GodotMedicalSilhouetteControl : Control
    {
        private static readonly Color BioViolet = new(0.71f, 0.29f, 0.92f, 1.0f);
        private static readonly Color BurnOrange = new(0.96f, 0.48f, 0.16f, 1.0f);
        private static readonly Color GridLine = new(1.0f, 1.0f, 1.0f, 0.06f);
        private static readonly string[] ZoneTags = { "HEAD", "TORSO", "L.ARM", "R.ARM", "L.LEG", "R.LEG" };
        private static readonly string[] PctLabels = BuildPrefixedLabels("", "%");
        private static readonly string[] InfLabels = BuildPrefixedLabels("I", "%");

        private static string[] BuildPrefixedLabels(string prefix, string suffix)
        {
            var arr = new string[101];
            for (var i = 0; i <= 100; i++) arr[i] = string.Concat(prefix, i.ToString(), suffix);
            return arr;
        }

        private static readonly Rect2[] ZoneRects =
        {
            new(62f, 12f, 44f, 40f),   // Head
            new(52f, 58f, 64f, 76f),   // Torso
            new(18f, 60f, 28f, 76f),   // LeftArm
            new(122f, 60f, 28f, 76f),  // RightArm
            new(52f, 140f, 28f, 82f),  // LeftLeg
            new(88f, 140f, 28f, 82f)   // RightLeg
        };

        private GodotMedicalAndSurvivalSystem _system;
        private MedicalZone _selected = MedicalZone.Torso;
        private float _pulseSec;
        private float _redrawAccumSec;

        public event Action<MedicalZone> ZoneSelected;

        public MedicalZone SelectedZone
        {
            get => _selected;
            set
            {
                if (_selected == value) return;
                _selected = value;
                QueueRedraw();
            }
        }

        public GodotMedicalSilhouetteControl()
        {
            Name = "MedicalBodySilhouette";
            CustomMinimumSize = new Vector2(168f, 234f);
            MouseFilter = MouseFilterEnum.Stop;
        }

        public void Bind(GodotMedicalAndSurvivalSystem system)
        {
            _system = system;
            QueueRedraw();
        }

        public void StepPulse(float dt)
        {
            if (!Visible || !IsVisibleInTree()) return;
            var clamped = MathF.Max(0f, dt);
            _pulseSec += clamped;
            _redrawAccumSec += clamped;
            if (_redrawAccumSec < 0.05f) return;
            _redrawAccumSec = 0f;
            QueueRedraw();
        }

        public override void _GuiInput(InputEvent @event)
        {
            if (@event is not InputEventMouseButton { Pressed: true, ButtonIndex: MouseButton.Left } mb) return;
            for (var i = 0; i < ZoneRects.Length; i++)
            {
                if (!ZoneRects[i].Grow(4f).HasPoint(mb.Position)) continue;
                _selected = (MedicalZone)i;
                ZoneSelected?.Invoke(_selected);
                QueueRedraw();
                AcceptEvent();
                return;
            }
        }

        public override void _Draw()
        {
            var size = Size.X > 1f && Size.Y > 1f ? Size : CustomMinimumSize;
            DrawRect(new Rect2(Vector2.Zero, size), GodotCrimsonTheme.Obsidian, true);
            DrawRect(new Rect2(Vector2.Zero, size), GodotCrimsonTheme.HairlineSoft, false, 1f);
            DrawTacticalGrid(size);
            DrawNeckAndJoints();

            var pulse = 0.55f + 0.45f * MathF.Sin(_pulseSec * 5.2f);
            for (var i = 0; i < ZoneRects.Length; i++)
            {
                var zone = (MedicalZone)i;
                var state = _system?.GetZone(zone);
                DrawSingleZone(zone, ZoneRects[i], state, pulse);
            }
        }

        private void DrawTacticalGrid(Vector2 size)
        {
            for (var x = 24f; x < size.X; x += 24f)
                DrawLine(new Vector2(x, 0f), new Vector2(x, size.Y), GridLine, 1f);
            for (var y = 24f; y < size.Y; y += 24f)
                DrawLine(new Vector2(0f, y), new Vector2(size.X, y), GridLine, 1f);
        }

        private void DrawNeckAndJoints()
        {
            var joint = new Color(0.24f, 0.24f, 0.28f, 0.8f);
            DrawRect(new Rect2(76f, 52f, 16f, 6f), joint, true);
            DrawLine(new Vector2(46f, 72f), new Vector2(52f, 72f), joint, 4f);
            DrawLine(new Vector2(116f, 72f), new Vector2(122f, 72f), joint, 4f);
            DrawLine(new Vector2(66f, 134f), new Vector2(66f, 140f), joint, 4f);
            DrawLine(new Vector2(102f, 134f), new Vector2(102f, 140f), joint, 4f);
        }

        private void DrawSingleZone(MedicalZone zone, Rect2 rect, BodyZoneState state, float pulse)
        {
            var accent = ResolveZoneColor(state);
            var critical = state != null && (state.IsActivelyBleeding || state.Has(MedicalCondition.ZombieBite)
                || (state.Has(MedicalCondition.Fracture) && !state.Splinted));
            var fillAlpha = critical ? (0.34f + 0.24f * pulse) : 0.28f;
            DrawRect(rect, new Color(accent.R, accent.G, accent.B, fillAlpha), true);

            var borderCol = _selected == zone ? GodotCrimsonTheme.Bone : accent;
            var borderW = _selected == zone ? 2.2f : (critical ? 1.8f : 1.1f);
            DrawRect(rect, borderCol, false, borderW);

            if (state != null)
                DrawZoneConditionOverlays(rect, state, pulse);

            var font = ThemeDB.FallbackFont;
            if (font == null) return;
            var label = ZoneTags[(int)zone];
            var hpIdx = state != null ? Math.Clamp((int)MathF.Round(state.Hp), 0, 100) : 100;
            var hpText = PctLabels[hpIdx];
            DrawString(font, new Vector2(rect.Position.X + 3f, rect.Position.Y + 13f), label, HorizontalAlignment.Left, rect.Size.X - 4f, 9, GodotCrimsonTheme.Bone);
            DrawString(font, new Vector2(rect.Position.X + 3f, rect.Position.Y + 25f), hpText, HorizontalAlignment.Left, rect.Size.X - 4f, 10, accent);

            var badge = FormatCompactConditionTag(state);
            if (!string.IsNullOrEmpty(badge))
                DrawString(font, new Vector2(rect.Position.X + 3f, rect.End.Y - 4f), badge, HorizontalAlignment.Left, rect.Size.X - 4f, 9, critical ? GodotCrimsonTheme.CrimsonBright : GodotCrimsonTheme.AmberWarn);
        }

        private void DrawZoneConditionOverlays(Rect2 rect, BodyZoneState state, float pulse)
        {
            if (state.Has(MedicalCondition.Fracture) && !state.Splinted)
            {
                DrawLine(rect.Position + new Vector2(4f, rect.Size.Y * 0.55f), rect.End - new Vector2(4f, rect.Size.Y * 0.25f), GodotCrimsonTheme.CrimsonBright, 2f);
                DrawLine(rect.Position + new Vector2(4f, rect.Size.Y * 0.72f), rect.End - new Vector2(4f, rect.Size.Y * 0.42f), GodotCrimsonTheme.AmberWarn, 1.5f);
            }
            if (state.IsActivelyBleeding)
                DrawCircle(new Vector2(rect.End.X - 7f, rect.Position.Y + 8f), 3.4f + pulse * 1.2f, GodotCrimsonTheme.CrimsonBright);
            if (state.Has(MedicalCondition.ZombieBite) || state.Has(MedicalCondition.Infected))
                DrawArc(rect.GetCenter(), MathF.Min(rect.Size.X, rect.Size.Y) * 0.32f, 0f, Mathf.Tau, 16, new Color(BioViolet.R, BioViolet.G, BioViolet.B, 0.5f + 0.45f * pulse), 1.8f);
        }

        public static Color ResolveZoneColor(BodyZoneState z)
        {
            if (z == null) return GodotCrimsonTheme.HpGood;
            if (z.Has(MedicalCondition.ZombieBite) || z.Has(MedicalCondition.Infected)) return BioViolet;
            if (z.IsActivelyBleeding || (z.Has(MedicalCondition.Fracture) && !z.Splinted) || z.Hp < 45f) return GodotCrimsonTheme.CrimsonBright;
            if (z.Has(MedicalCondition.Burn)) return BurnOrange;
            if (z.Hp < 85f || z.Has(MedicalCondition.Fracture) || z.Has(MedicalCondition.DeepWound)) return GodotCrimsonTheme.AmberWarn;
            return GodotCrimsonTheme.HpGood;
        }

        public static string FormatCompactConditionTag(BodyZoneState z)
        {
            if (z == null) return "";
            if (z.Has(MedicalCondition.ZombieBite)) return z.AntibioticsActive ? "ABX" : "BITE";
            if (z.Has(MedicalCondition.Infected))
            {
                if (z.AntibioticsActive) return "ABX";
                var infIdx = Math.Clamp((int)MathF.Round(z.InfectionProgress), 0, 100);
                return InfLabels[infIdx];
            }
            if (z.IsActivelyBleeding) return "BLD";
            if (z.Has(MedicalCondition.Fracture)) return z.Splinted ? "SPL" : "FRC";
            if (z.Has(MedicalCondition.Burn)) return "BRN";
            if (z.Bandaged) return "BND";
            return "";
        }
    }
}
