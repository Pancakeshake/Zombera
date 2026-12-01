// GodotStealthHudPill.cs — Milestone G39 (Lane A15): Compact Crimson Containment Stealth Eye &
// Acoustic Noise indicator pill (visible ONLY when crouched, alerted, or noise-pulsing; 100% hidden
// when standing calmly or in QA/menu mode!).

using System;
using Godot;

namespace Zombera.GodotSpike;

internal sealed partial class StealthEyeGlyph : Control
{
    private AlertState _alert = AlertState.Unaware;
    private float _openness01;
    private Color _color = GodotCrimsonTheme.StaminaCol;

    public StealthEyeGlyph()
    {
        CustomMinimumSize = new Vector2(28f, 18f);
        MouseFilter = MouseFilterEnum.Ignore;
    }

    public void SetVisual(AlertState alert, float openness01, Color color)
    {
        _alert = alert;
        _openness01 = Math.Clamp(openness01, 0.08f, 1f);
        _color = color;
        QueueRedraw();
    }

    public override void _Draw()
    {
        var c = Size * 0.5f;
        var rx = 11f;
        var ry = 2.2f + _openness01 * 5.2f;
        var left = new Vector2(c.X - rx, c.Y);
        var right = new Vector2(c.X + rx, c.Y);
        var top = new Vector2(c.X, c.Y - ry);
        var bot = new Vector2(c.X, c.Y + ry);

        DrawLine(left, top, _color, 1.6f);
        DrawLine(top, right, _color, 1.6f);
        DrawLine(right, bot, _color, 1.6f);
        DrawLine(bot, left, _color, 1.6f);

        var pupilR = _alert == AlertState.Alerted ? 3.2f : _alert == AlertState.Suspicious ? 2.4f : 1.5f;
        DrawCircle(c, pupilR, _color);
    }
}

public sealed class GodotStealthHudPill
{
    private CanvasLayer _layer;
    private PanelContainer _pill;
    private StealthEyeGlyph _eye;
    private Label _stateLbl, _metaLbl, _musicLbl;
    private ProgressBar _noiseBar;

    public bool IsVisible => _pill != null && GodotObject.IsInstanceValid(_pill) && _pill.Visible;

    public void Initialize(Node3D parent)
    {
        if (parent == null || _layer != null) return;
        _layer = new CanvasLayer { Name = "CrimsonStealthPillLayer", Layer = 7 };
        _layer.TreeExiting += ClearRefs;
        parent.AddChild(_layer);

        _pill = new PanelContainer
        {
            Name = "StealthEyeNoisePill",
            Visible = false,
            AnchorLeft = 0.5f, AnchorRight = 0.5f, AnchorTop = 1.0f, AnchorBottom = 1.0f,
            OffsetLeft = -168, OffsetRight = 168, OffsetTop = -84, OffsetBottom = -46,
            MouseFilter = Control.MouseFilterEnum.Ignore
        };
        _pill.AddThemeStyleboxOverride("panel",
            GodotCrimsonTheme.MakeBox(GodotCrimsonTheme.PanelDeep, GodotCrimsonTheme.Hairline, 1, 2, 10, 6, leftSlashW: 3));

        var row = new HBoxContainer { MouseFilter = Control.MouseFilterEnum.Ignore };
        row.AddThemeConstantOverride("separation", 8);
        _pill.AddChild(row);

        _eye = new StealthEyeGlyph();
        row.AddChild(_eye);

        var mid = new VBoxContainer { SizeFlagsHorizontal = Control.SizeFlags.ExpandFill, MouseFilter = Control.MouseFilterEnum.Ignore };
        mid.AddThemeConstantOverride("separation", 2);

        var topLine = new HBoxContainer { MouseFilter = Control.MouseFilterEnum.Ignore };
        topLine.AddThemeConstantOverride("separation", 6);
        _stateLbl = GodotCrimsonTheme.MakeLabel("HIDDEN", 11, GodotCrimsonTheme.StaminaCol);
        _stateLbl.MouseFilter = Control.MouseFilterEnum.Ignore;
        _metaLbl = GodotCrimsonTheme.MakeLabel("2.5m · GRASS", 10, GodotCrimsonTheme.Muted);
        _metaLbl.SizeFlagsHorizontal = Control.SizeFlags.ExpandFill;
        _metaLbl.MouseFilter = Control.MouseFilterEnum.Ignore;
        _musicLbl = GodotCrimsonTheme.MakeLabel("CALM", 10, GodotCrimsonTheme.Bone, HorizontalAlignment.Right);
        _musicLbl.MouseFilter = Control.MouseFilterEnum.Ignore;
        topLine.AddChild(_stateLbl);
        topLine.AddChild(_metaLbl);
        topLine.AddChild(_musicLbl);

        _noiseBar = new ProgressBar
        {
            MinValue = 0, MaxValue = 20, Value = 2.5,
            ShowPercentage = false,
            CustomMinimumSize = new Vector2(0, 6),
            MouseFilter = Control.MouseFilterEnum.Ignore
        };
        mid.AddChild(topLine);
        mid.AddChild(_noiseBar);
        row.AddChild(mid);

        _layer.AddChild(_pill);
    }

    public void Dispose()
    {
        if (_layer != null && GodotObject.IsInstanceValid(_layer)) _layer.QueueFree();
        ClearRefs();
    }

    public void Update(
        PlayerStance stance,
        float noiseRadiusM,
        SurfaceType surface,
        int suspiciousCount,
        int alertedCount,
        MusicState musicState,
        bool isPlaying,
        bool hideHud,
        bool activePulse)
    {
        if (_pill == null || !GodotObject.IsInstanceValid(_pill)) return;
        var shouldShow = isPlaying && !hideHud &&
            (stance == PlayerStance.Crouched || alertedCount > 0 || suspiciousCount > 0 || activePulse);
        _pill.Visible = shouldShow;
        if (!shouldShow) return;

        var alert = alertedCount > 0 ? AlertState.Alerted
            : suspiciousCount > 0 ? AlertState.Suspicious
            : AlertState.Unaware;
        var col = alert == AlertState.Alerted ? GodotCrimsonTheme.CrimsonBright
            : alert == AlertState.Suspicious ? GodotCrimsonTheme.AmberWarn
            : noiseRadiusM > 4.2f ? GodotCrimsonTheme.AmberWarn
            : GodotCrimsonTheme.StaminaCol;
        var openness = alert == AlertState.Alerted ? 1.0f
            : alert == AlertState.Suspicious ? 0.58f
            : stance == PlayerStance.Crouched ? 0.14f : 0.35f;

        _pill.AddThemeStyleboxOverride("panel",
            GodotCrimsonTheme.MakeBox(GodotCrimsonTheme.PanelDeep, col, 1, 2, 10, 6, leftSlashW: 3));
        _eye.SetVisual(alert, openness, col);

        _stateLbl.Text = alert == AlertState.Alerted ? $"DETECTED (!{alertedCount})"
            : alert == AlertState.Suspicious ? $"CAUTION (?{suspiciousCount})"
            : stance == PlayerStance.Crouched ? "HIDDEN [C]" : "NOISE";
        _stateLbl.AddThemeColorOverride("font_color", col);
        _metaLbl.Text = $"{noiseRadiusM:F1}m · {surface.ToString().ToUpperInvariant()}";
        _musicLbl.Text = musicState.ToString().ToUpperInvariant();
        _musicLbl.AddThemeColorOverride("font_color", musicState >= MusicState.Combat ? GodotCrimsonTheme.CrimsonBright : GodotCrimsonTheme.Muted);
        _noiseBar.Value = Math.Clamp(noiseRadiusM, 0f, 20f);
    }

    private void ClearRefs()
    {
        _layer = null; _pill = null; _eye = null;
    }
}
