// GodotCharacterCreatorView.Dossier.cs — right SURVIVOR DOSSIER column (GENETICS with XP-boost
// tooltips + all 15 skills), left-column color-wheel sections, and legacy draft-array migration.

using System;
using Godot;

namespace Zombera.GodotSpike
{
    public sealed partial class GodotCharacterCreatorView
    {
        private static readonly Color[] SkinColors =
        {
            new(0.94f, 0.81f, 0.71f), new(0.88f, 0.71f, 0.58f), new(0.78f, 0.57f, 0.42f),
            new(0.61f, 0.42f, 0.29f), new(0.41f, 0.27f, 0.19f)
        };

        private Control BuildColorWheelSection(string title, Color[] swatches, Action<int> onSwatch, Action<Color> onWheel)
        {
            var box = new VBoxContainer(); box.AddThemeConstantOverride("separation", 4);
            box.AddChild(GodotCrimsonTheme.MakeLabel(title, 10, GodotCrimsonTheme.Muted));
            box.AddChild(BuildSwatchRow(swatches, onSwatch));
            var picker = new ColorPickerButton { CustomMinimumSize = new Vector2(0, 24), Color = swatches[0], EditAlpha = false, Text = "COLOR WHEEL…" };
            picker.ColorChanged += c => { if (_suppressSignals) return; onWheel(c); };
            box.AddChild(picker);
            return box;
        }

        private Control BuildRightDossierColumn()
        {
            var col = CreateGlassScrollColumn(340, out var panel);
            col.AddChild(GodotCrimsonTheme.MakeLabel("SURVIVOR DOSSIER", 12, GodotCrimsonTheme.CrimsonBright));
            _nameEdit = new LineEdit { MaxLength = 28, PlaceholderText = "Survivor Name", CustomMinimumSize = new Vector2(0, 32) };
            _nameEdit.AddThemeStyleboxOverride("normal", GodotCrimsonTheme.MakeBox(GodotCrimsonTheme.PanelDeep, GodotCrimsonTheme.Hairline, 1, 2, 10, 4));
            _nameEdit.AddThemeColorOverride("font_color", GodotCrimsonTheme.Bone);
            _nameEdit.TextChanged += txt => { if (_suppressSignals) return; CurrentDraft.Name = txt; RebuildRosterDock(); };
            col.AddChild(_nameEdit);
            _roleBadge = GodotCrimsonTheme.MakeLabel("ROLE // LEADER", 11, GodotCrimsonTheme.Muted); col.AddChild(_roleBadge);
            col.AddChild(GodotCrimsonTheme.MakeHairline());

            var genHeader = MakeRow(6);
            genHeader.AddChild(GodotCrimsonTheme.MakeLabel("GENETICS", 11, GodotCrimsonTheme.Muted));
            genHeader.AddChild(new Control { SizeFlagsHorizontal = SizeFlags.ExpandFill });
            var rerollBtn = GodotCrimsonTheme.MakeCompactButton("REROLL", false, 10, 24);
            rerollBtn.Pressed += RerollAttributesAndSkills;
            genHeader.AddChild(rerollBtn); col.AddChild(genHeader);

            var barBg = GodotCrimsonTheme.MakeBox(GodotCrimsonTheme.PanelDeep, GodotCrimsonTheme.HairlineSoft, 1, 1, 0, 0);
            var barFill = GodotCrimsonTheme.MakeBox(GodotCrimsonTheme.CrimsonFill, GodotCrimsonTheme.CrimsonBright, 0, 1, 0, 0);
            for (var i = 0; i < AttrNames.Length; i++)
            {
                var line = MakeRow(6);
                line.TooltipText = $"{AttrNames[i]}  {GodotSurvivorDraft.GeneticBoostLabels[i % GodotSurvivorDraft.GeneticBoostLabels.Length]}";
                var lbl = GodotCrimsonTheme.MakeLabel(AttrNames[i], 11, GodotCrimsonTheme.Bone); lbl.CustomMinimumSize = new Vector2(36, 0);
                var bar = new ProgressBar { MinValue = 1, MaxValue = 10, Value = 6, ShowPercentage = false, SizeFlagsHorizontal = SizeFlags.ExpandFill, CustomMinimumSize = new Vector2(0, 14) };
                bar.AddThemeStyleboxOverride("background", barBg); bar.AddThemeStyleboxOverride("fill", barFill);
                var val = GodotCrimsonTheme.MakeLabel("6", 11, GodotCrimsonTheme.Bone, HorizontalAlignment.Right); val.CustomMinimumSize = new Vector2(22, 0);
                _attrBars[i] = bar; _attrVals[i] = val; line.AddChild(lbl); line.AddChild(bar); line.AddChild(val); col.AddChild(line);
            }
            var boostHint = GodotCrimsonTheme.MakeLabel("hover a trait for its skill XP boost", 9, GodotCrimsonTheme.Muted);
            boostHint.AutowrapMode = TextServer.AutowrapMode.WordSmart; col.AddChild(boostHint);

            col.AddChild(GodotCrimsonTheme.MakeHairline());
            col.AddChild(GodotCrimsonTheme.MakeLabel("SKILLS & INSPIRATIONS (● 1.5x · ●● 2.25x)", 10, GodotCrimsonTheme.Muted));
            for (var i = 0; i < GodotSurvivorDraft.AllSkillNames.Length; i++)
            {
                var line = MakeRow(6);
                var n = GodotCrimsonTheme.MakeLabel(GodotSurvivorDraft.AllSkillNames[i], 11, GodotCrimsonTheme.Bone); n.SizeFlagsHorizontal = SizeFlags.ExpandFill;
                var p = GodotCrimsonTheme.MakeLabel("", 11, GodotCrimsonTheme.AmberWarn, HorizontalAlignment.Right); p.CustomMinimumSize = new Vector2(56, 0);
                var l = GodotCrimsonTheme.MakeLabel("Lv 2", 11, GodotCrimsonTheme.Muted, HorizontalAlignment.Right); l.CustomMinimumSize = new Vector2(36, 0);
                _skillPassions[i] = p; _skillLevels[i] = l; line.AddChild(n); line.AddChild(p); line.AddChild(l); col.AddChild(line);
            }
            return panel;
        }

        private void RerollAttributesAndSkills()
        {
            var d = CurrentDraft; EnsureDraftArrays(d);
            for (var i = 0; i < d.Attributes.Length; i++) d.Attributes[i] = _rng.Next(3, 10);
            for (var i = 0; i < d.SkillLevels.Length; i++)
            {
                d.SkillLevels[i] = _rng.Next(1, 8);
                var r = _rng.Next(100); d.SkillInspirations[i] = r < 18 ? 2 : (r < 48 ? 1 : 0);
            }
            LoadSelectedMemberIntoUi(false);
        }

        private static void EnsureDraftArrays(GodotSurvivorDraft d)
        {
            d.SkillLevels = ResizeInts(d.SkillLevels, 15, 1);
            d.SkillInspirations = ResizeInts(d.SkillInspirations, 15, 0);
            d.Attributes = ResizeInts(d.Attributes, 6, 6);
            if (d.BodyDna == null || d.BodyDna.Length < 9)
            {
                var b = new float[9];
                for (var i = 0; i < 9; i++) b[i] = d.BodyDna != null && i < d.BodyDna.Length ? d.BodyDna[i] : 0.5f;
                d.BodyDna = b;
            }
        }

        private static int[] ResizeInts(int[] src, int n, int fill)
        {
            if (src != null && src.Length == n) return src;
            var r = new int[n];
            for (var i = 0; i < n; i++) r[i] = src != null && i < src.Length ? src[i] : fill;
            return r;
        }
    }
}
