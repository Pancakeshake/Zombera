// GodotStealthHudPill.cs — Milestone G39 / L17: Compact Crimson Containment Stealth Eye &
// Acoustic Noise indicator pill anchored cleanly below the top Tactical Compass (y=94..132,
// zero overlap with Top Bar, Compass, Bottom Squad Deck, Loot/NPC prompts, or Radio Feed).
// Zero per-frame StyleBox allocations; instant crimson/cyan pulse on Spotted vs Hidden transitions.

using System;
using Godot;

namespace Zombera.GodotSpike;

internal sealed partial class StealthEyeGlyph : Control
{
    private AlertState _alert = AlertState.Unaware;
    private float _openness01;
    private float _pulse01;
    private StealthTransitionKind _transition;
    private Color _color = GodotCrimsonTheme.StaminaCol;

    public StealthEyeGlyph()
    {
        CustomMinimumSize = new Vector2(30f, 20f);
        MouseFilter = MouseFilterEnum.Ignore;
    }

    public void SetVisual(AlertState alert, float openness01, Color color, StealthTransitionKind transition, float pulse01)
    {
        _alert = alert;
        _openness01 = Math.Clamp(openness01, 0.08f, 1f);
        _color = color;
        _transition = transition;
        _pulse01 = Math.Clamp(pulse01, 0f, 1f);
        QueueRedraw();
    }

    public override void _Draw()
    {
        var c = Size * 0.5f;
        var rx = 11.5f;
        var ry = 2.0f + _openness01 * 5.6f;
        var left = new Vector2(c.X - rx, c.Y);
        var right = new Vector2(c.X + rx, c.Y);
        var top = new Vector2(c.X, c.Y - ry);
        var bot = new Vector2(c.X, c.Y + ry);

        if (_pulse01 > 0.02f && _transition != StealthTransitionKind.None)
        {
            var haloR = _transition == StealthTransitionKind.Spotted
                ? 5.5f + (1f - _pulse01) * 7.0f
                : 11.0f - (1f - _pulse01) * 5.0f;
            var haloCol = new Color(_color.R, _color.G, _color.B, _pulse01 * 0.72f);
            DrawArc(c, haloR, 0f, Mathf.Tau, 18, haloCol, 1.8f);
        }

        DrawLine(left, top, _color, 1.7f);
        DrawLine(top, right, _color, 1.7f);
        DrawLine(right, bot, _color, 1.7f);
        DrawLine(bot, left, _color, 1.7f);

        var pupilR = _alert == AlertState.Alerted ? 3.4f : _alert == AlertState.Suspicious ? 2.4f : 1.4f;
        DrawCircle(c, pupilR, _color);
    }
}

public sealed class GodotStealthHudPill
{
    public const float PillOffsetLeft = -164f;
    public const float PillOffsetRight = 164f;
    public const float PillOffsetTop = 94f;
    public const float PillOffsetBottom = 132f;

    private static readonly Color ColHiddenPulse = new(0.18f, 0.90f, 0.78f, 1.0f);
    private static readonly Color ColSpottedPulse = new(1.00f, 0.16f, 0.22f, 1.0f);
    private static readonly string[] SurfaceNames = { "ASPHALT", "GRASS", "DIRT", "WOOD", "METAL", "WATER" };
    private static readonly string[] MusicNames = { "CALM", "TENSION", "COMBAT", "HORDE" };

    private CanvasLayer _layer;
    private PanelContainer _pill;
    private StealthEyeGlyph _eye;
    private Label _stateLbl, _metaLbl, _musicLbl;
    private ProgressBar _noiseBar;

    private StyleBoxFlat _boxHidden, _boxCaution, _boxDetected, _boxSpottedPulse, _boxHiddenPulse;
    private AlertState _prevAlert = AlertState.Unaware;
    private bool _prevCrouched;
    private StealthTransitionKind _lastTransition = StealthTransitionKind.None;
    private float _pulseRemainingSec;
    private float _pulseDurationSec = 0.55f;

    private int _lastBoxBucket = -1;
    private AlertState _lastDrawnAlert = (AlertState)255;
    private PlayerStance _lastDrawnStance = (PlayerStance)255;
    private SurfaceType _lastDrawnSurface = (SurfaceType)255;
    private MusicState _lastDrawnMusic = (MusicState)255;
    private int _lastRadiusDeci = -1;
    private int _lastCountKey = -1;

    public bool IsVisible => _pill != null && GodotObject.IsInstanceValid(_pill) && _pill.Visible;
    public bool IsClearOfHudDecks =>
        _pill == null || !GodotObject.IsInstanceValid(_pill)
            ? PillOffsetTop > 88f && PillOffsetBottom < 200f
            : _pill.AnchorTop <= 0.01f && _pill.OffsetTop > 88f && _pill.OffsetBottom < 200f;
    public StealthTransitionKind LastTransitionKind => _lastTransition;
    public SurfaceType LastDisplayedSurface => _lastDrawnSurface;
    public string LastMetaText => _metaLbl != null && GodotObject.IsInstanceValid(_metaLbl) ? _metaLbl.Text : string.Empty;
    public float VisualPulseIntensity01 =>
        _pulseDurationSec > 0.001f ? Math.Clamp(_pulseRemainingSec / _pulseDurationSec, 0f, 1f) : 0f;

    public void Initialize(Node3D parent)
    {
        if (parent == null || _layer != null) return;
        _layer = new CanvasLayer { Name = "CrimsonStealthPillLayer", Layer = 7 };
        _layer.TreeExiting += ClearRefs;
        parent.AddChild(_layer);

        _boxHidden = GodotCrimsonTheme.MakeBox(GodotCrimsonTheme.PanelDeep, GodotCrimsonTheme.StaminaCol, 1, 2, 10, 5, leftSlashW: 3);
        _boxCaution = GodotCrimsonTheme.MakeBox(GodotCrimsonTheme.PanelDeep, GodotCrimsonTheme.AmberWarn, 1, 2, 10, 5, leftSlashW: 3);
        _boxDetected = GodotCrimsonTheme.MakeBox(GodotCrimsonTheme.PanelDeep, GodotCrimsonTheme.CrimsonBright, 1, 2, 10, 5, leftSlashW: 3);
        _boxSpottedPulse = GodotCrimsonTheme.MakeBox(new Color(0.24f, 0.04f, 0.06f, 0.96f), ColSpottedPulse, 2, 2, 10, 5, leftSlashW: 4);
        _boxHiddenPulse = GodotCrimsonTheme.MakeBox(new Color(0.04f, 0.16f, 0.16f, 0.95f), ColHiddenPulse, 2, 2, 10, 5, leftSlashW: 4);

        _pill = new PanelContainer
        {
            Name = "StealthEyeNoisePill",
            Visible = false,
            AnchorLeft = 0.5f, AnchorRight = 0.5f, AnchorTop = 0.0f, AnchorBottom = 0.0f,
            OffsetLeft = PillOffsetLeft, OffsetRight = PillOffsetRight,
            OffsetTop = PillOffsetTop, OffsetBottom = PillOffsetBottom,
            MouseFilter = Control.MouseFilterEnum.Ignore
        };
        _pill.AddThemeStyleboxOverride("panel", _boxHidden);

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
        _metaLbl = GodotCrimsonTheme.MakeLabel("2.0m · GRASS", 10, GodotCrimsonTheme.Muted);
        _metaLbl.SizeFlagsHorizontal = Control.SizeFlags.ExpandFill;
        _metaLbl.MouseFilter = Control.MouseFilterEnum.Ignore;
        _musicLbl = GodotCrimsonTheme.MakeLabel("CALM", 10, GodotCrimsonTheme.Bone, HorizontalAlignment.Right);
        _musicLbl.MouseFilter = Control.MouseFilterEnum.Ignore;
        topLine.AddChild(_stateLbl);
        topLine.AddChild(_metaLbl);
        topLine.AddChild(_musicLbl);

        _noiseBar = new ProgressBar
        {
            MinValue = 0, MaxValue = 36, Value = 2.0,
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

    public void TriggerTransitionPulse(StealthTransitionKind kind)
    {
        if (kind == StealthTransitionKind.None) return;
        _lastTransition = kind;
        _pulseDurationSec = kind == StealthTransitionKind.Spotted ? 0.65f : 0.55f;
        _pulseRemainingSec = _pulseDurationSec;
    }

    public void ResetPulseState()
    {
        _prevAlert = AlertState.Unaware;
        _prevCrouched = false;
        _lastTransition = StealthTransitionKind.None;
        _pulseRemainingSec = 0f;
        _lastBoxBucket = -1;
        _lastDrawnSurface = (SurfaceType)255;
        _lastRadiusDeci = -1;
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
        bool activePulse,
        float dt = 0.016f,
        StealthTransitionKind externalTransition = StealthTransitionKind.None,
        float externalPulse01 = 0f)
    {
        var alert = alertedCount > 0 ? AlertState.Alerted
            : suspiciousCount > 0 ? AlertState.Suspicious
            : AlertState.Unaware;
        var crouched = stance == PlayerStance.Crouched;

        StepTransitionPulse(alert, crouched, MathF.Max(0f, dt), externalTransition, externalPulse01);

        if (_pill == null || !GodotObject.IsInstanceValid(_pill)) return;
        var pulse01 = VisualPulseIntensity01;
        var shouldShow = isPlaying && !hideHud &&
            (crouched || alert != AlertState.Unaware || activePulse || pulse01 > 0.05f);
        _pill.Visible = shouldShow;
        if (!shouldShow) return;

        var col = ResolveAccentColor(alert, noiseRadiusM, pulse01);
        var openness = ResolveEyeOpenness(alert, crouched, pulse01);
        ApplyCachedBox(alert, pulse01);
        _eye.SetVisual(alert, openness, col, _lastTransition, pulse01);
        SyncLabelsIfChanged(alert, stance, surface, musicState, noiseRadiusM, suspiciousCount, alertedCount, col);
        _noiseBar.Value = Math.Clamp(noiseRadiusM, 0f, 36f);
    }

    private void StepTransitionPulse(
        AlertState alert, bool crouched, float dt, StealthTransitionKind externalTransition, float externalPulse01)
    {
        if (alert == AlertState.Alerted && _prevAlert != AlertState.Alerted)
            TriggerTransitionPulse(StealthTransitionKind.Spotted);
        else if (alert == AlertState.Unaware && (_prevAlert != AlertState.Unaware || (crouched && !_prevCrouched)))
            TriggerTransitionPulse(StealthTransitionKind.Hidden);
        else if (alert == AlertState.Suspicious && _prevAlert == AlertState.Unaware)
            TriggerTransitionPulse(StealthTransitionKind.Caution);
        else if (externalTransition != StealthTransitionKind.None && externalPulse01 > VisualPulseIntensity01)
        {
            _lastTransition = externalTransition;
            _pulseDurationSec = externalTransition == StealthTransitionKind.Spotted ? 0.65f : 0.55f;
            _pulseRemainingSec = externalPulse01 * _pulseDurationSec;
        }
        else if (_pulseRemainingSec > 0f)
        {
            _pulseRemainingSec = MathF.Max(0f, _pulseRemainingSec - dt);
        }

        _prevAlert = alert;
        _prevCrouched = crouched;
    }

    private Color ResolveAccentColor(AlertState alert, float noiseRadiusM, float pulse01)
    {
        if (pulse01 > 0.25f && _lastTransition == StealthTransitionKind.Spotted) return ColSpottedPulse;
        if (pulse01 > 0.25f && _lastTransition == StealthTransitionKind.Hidden) return ColHiddenPulse;
        if (alert == AlertState.Alerted) return GodotCrimsonTheme.CrimsonBright;
        if (alert == AlertState.Suspicious || noiseRadiusM > 6.5f) return GodotCrimsonTheme.AmberWarn;
        return GodotCrimsonTheme.StaminaCol;
    }

    private float ResolveEyeOpenness(AlertState alert, bool crouched, float pulse01)
    {
        if (alert == AlertState.Alerted) return 1.0f;
        if (alert == AlertState.Suspicious) return 0.58f;
        var baseOpen = crouched ? 0.14f : 0.34f;
        return _lastTransition == StealthTransitionKind.Hidden ? MathF.Max(0.10f, baseOpen * (1f - 0.35f * pulse01)) : baseOpen;
    }

    private void ApplyCachedBox(AlertState alert, float pulse01)
    {
        var bucket = pulse01 > 0.25f && _lastTransition == StealthTransitionKind.Spotted ? 3
            : pulse01 > 0.25f && _lastTransition == StealthTransitionKind.Hidden ? 4
            : alert == AlertState.Alerted ? 2
            : alert == AlertState.Suspicious ? 1 : 0;
        if (bucket == _lastBoxBucket) return;
        _lastBoxBucket = bucket;
        var box = bucket switch
        {
            3 => _boxSpottedPulse,
            4 => _boxHiddenPulse,
            2 => _boxDetected,
            1 => _boxCaution,
            _ => _boxHidden
        };
        _pill.AddThemeStyleboxOverride("panel", box);
    }

    private void SyncLabelsIfChanged(
        AlertState alert, PlayerStance stance, SurfaceType surface, MusicState musicState,
        float noiseRadiusM, int suspiciousCount, int alertedCount, Color col)
    {
        var countKey = (alertedCount << 8) | (suspiciousCount & 0xFF);
        if (alert != _lastDrawnAlert || stance != _lastDrawnStance || countKey != _lastCountKey)
        {
            _lastDrawnAlert = alert;
            _lastDrawnStance = stance;
            _lastCountKey = countKey;
            _stateLbl.Text = alert == AlertState.Alerted ? $"SPOTTED (!{alertedCount})"
                : alert == AlertState.Suspicious ? $"CAUTION (?{suspiciousCount})"
                : stance == PlayerStance.Crouched ? "HIDDEN [C]" : "CLEAR";
            _stateLbl.AddThemeColorOverride("font_color", col);
        }

        var radiusDeci = (int)MathF.Round(noiseRadiusM * 10f);
        if (radiusDeci != _lastRadiusDeci || surface != _lastDrawnSurface)
        {
            _lastRadiusDeci = radiusDeci;
            _lastDrawnSurface = surface;
            _metaLbl.Text = $"{radiusDeci * 0.1f:F1}m · {SurfaceNames[(int)surface]}";
        }

        if (musicState != _lastDrawnMusic)
        {
            _lastDrawnMusic = musicState;
            _musicLbl.Text = MusicNames[(int)musicState];
            _musicLbl.AddThemeColorOverride("font_color",
                musicState >= MusicState.Combat ? GodotCrimsonTheme.CrimsonBright : GodotCrimsonTheme.Muted);
        }
    }

    private void ClearRefs()
    {
        _layer = null; _pill = null; _eye = null;
        _boxHidden = null; _boxCaution = null; _boxDetected = null; _boxSpottedPulse = null; _boxHiddenPulse = null;
        _lastBoxBucket = -1;
    }
}
