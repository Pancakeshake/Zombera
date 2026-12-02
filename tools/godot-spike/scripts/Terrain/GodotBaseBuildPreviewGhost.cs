// GodotBaseBuildPreviewGhost.cs — P7 RimWorld-style snapping build-placement blueprint preview hologram
// for Build Mode [B]: translucent blueprint cyan/emerald valid fill + crisp 12-edge wireframe outline
// + floating 3D ingredient readout label (crimson when blocked). CastShadow = Off, zero per-frame allocs.

using System;
using Godot;

namespace Zombera.GodotSpike;

public sealed class GodotBaseBuildPreviewGhost
{
    private const float SnapCell = 1.0f;

    private MeshInstance3D _ghost;
    private MeshInstance3D _wireframe;
    private Label3D _readoutLabel;
    private StandardMaterial3D _matValid;
    private StandardMaterial3D _matBlocked;
    private StandardMaterial3D _wireValid;
    private StandardMaterial3D _wireBlocked;
    private Vector3 _footprint = Vector3.One;
    private string _lastReadout = "";

    public bool Active { get; private set; }
    public bool LastValid { get; private set; }
    public Vector3 LastSnapped { get; private set; }
    public float LastYawDeg { get; private set; }
    public string LastReadout => _lastReadout;

    public void Initialize(Node3D parent, Vector3 footprint)
    {
        if (parent == null || _ghost != null) return;
        _footprint = footprint;
        _matValid = MakeHologram(new Color(0.14f, 0.84f, 0.88f, 0.34f));   // blueprint cyan-emerald
        _matBlocked = MakeHologram(new Color(0.94f, 0.16f, 0.18f, 0.42f)); // crimson blocked
        _wireValid = MakeWireframeMat(new Color(0.30f, 0.96f, 0.98f));
        _wireBlocked = MakeWireframeMat(new Color(1.00f, 0.28f, 0.28f));

        _ghost = new MeshInstance3D
        {
            Name = "BuildPreviewGhost",
            Mesh = new BoxMesh { Size = footprint },
            CastShadow = GeometryInstance3D.ShadowCastingSetting.Off,
            MaterialOverride = _matValid,
            Visible = false,
        };
        _wireframe = new MeshInstance3D
        {
            Name = "BuildPreviewWireframe",
            Mesh = GodotBlueprintCatalog.BuildBoxWireframeMesh(footprint),
            CastShadow = GeometryInstance3D.ShadowCastingSetting.Off,
            MaterialOverride = _wireValid,
        };
        _readoutLabel = new Label3D
        {
            Name = "BuildPreviewIngredients",
            Text = "",
            Position = new Vector3(0f, footprint.Y * 0.5f + 0.55f, 0f),
            Billboard = BaseMaterial3D.BillboardModeEnum.Enabled,
            NoDepthTest = true,
            FontSize = 24,
            OutlineSize = 5,
            Modulate = new Color(0.76f, 0.96f, 1.0f),
            OutlineModulate = new Color(0.04f, 0.05f, 0.07f, 0.95f),
            Visible = false,
        };
        _ghost.AddChild(_wireframe);
        _ghost.AddChild(_readoutLabel);
        parent.AddChild(_ghost);
    }

    public void SetActive(bool on)
    {
        Active = on;
        if (_ghost != null) _ghost.Visible = on;
    }

    public void SetPieceFootprint(Vector3 footprint, float yawDeg = 0f, string ingredientReadout = null)
    {
        _footprint = footprint;
        LastYawDeg = yawDeg;
        if (_ghost != null)
        {
            if (_ghost.Mesh is BoxMesh bm) bm.Size = footprint;
            if (_wireframe != null) _wireframe.Mesh = GodotBlueprintCatalog.BuildBoxWireframeMesh(footprint);
            _ghost.Rotation = new Vector3(0f, Mathf.DegToRad(yawDeg), 0f);
            if (_readoutLabel != null) _readoutLabel.Position = new Vector3(0f, footprint.Y * 0.5f + 0.55f, 0f);
        }
        if (ingredientReadout != null) SetIngredientReadout(ingredientReadout);
    }

    public void SetIngredientReadout(string text)
    {
        var clean = text ?? "";
        if (string.Equals(clean, _lastReadout, StringComparison.Ordinal)) return;
        _lastReadout = clean;
        if (_readoutLabel == null) return;
        _readoutLabel.Text = clean;
        _readoutLabel.Visible = clean.Length > 0;
    }

    public static string FormatPieceReadout(string pieceId) =>
        GodotBlueprintCatalog.FormatIngredients(pieceId);

    // Snaps to the build grid and swaps to cached materials — zero allocations per call.
    public void UpdatePreview(Vector3 worldPos, bool valid)
    {
        if (_ghost == null) return;
        var snapped = new Vector3(
            Mathf.Round(worldPos.X / SnapCell) * SnapCell,
            worldPos.Y,
            Mathf.Round(worldPos.Z / SnapCell) * SnapCell);
        LastSnapped = snapped;
        LastValid = valid;
        _ghost.Position = snapped;
        _ghost.MaterialOverride = valid ? _matValid : _matBlocked;
        if (_wireframe != null) _wireframe.MaterialOverride = valid ? _wireValid : _wireBlocked;
        if (_readoutLabel != null)
            _readoutLabel.Modulate = valid ? new Color(0.76f, 0.96f, 1.0f) : new Color(1.0f, 0.42f, 0.40f);
    }

    public void UpdatePreview(Vector3 worldPos, float yawDeg, bool valid, string ingredientReadout = null)
    {
        LastYawDeg = yawDeg;
        if (_ghost != null) _ghost.Rotation = new Vector3(0f, Mathf.DegToRad(yawDeg), 0f);
        if (ingredientReadout != null) SetIngredientReadout(ingredientReadout);
        UpdatePreview(worldPos, valid);
    }

    private static StandardMaterial3D MakeHologram(Color c) => new()
    {
        AlbedoColor = c,
        Transparency = BaseMaterial3D.TransparencyEnum.Alpha,
        ShadingMode = BaseMaterial3D.ShadingModeEnum.Unshaded,
        EmissionEnabled = true,
        Emission = new Color(c.R, c.G, c.B),
        EmissionEnergyMultiplier = 1.2f,
    };

    private static StandardMaterial3D MakeWireframeMat(Color c) => new()
    {
        AlbedoColor = c,
        ShadingMode = BaseMaterial3D.ShadingModeEnum.Unshaded,
        EmissionEnabled = true,
        Emission = c,
        EmissionEnergyMultiplier = 1.45f,
    };

    public bool SelfCheck(Node3D parent)
    {
        Initialize(parent, new Vector3(1f, 1f, 1f));
        SetActive(true);
        SetIngredientReadout(FormatPieceReadout("wall"));
        UpdatePreview(new Vector3(3.4f, 0f, -7.6f), true);
        var snapOk = LastSnapped.X == 3f && LastSnapped.Z == -8f && Active && _ghost.MaterialOverride == _matValid;
        UpdatePreview(new Vector3(3.4f, 0f, -7.6f), false);
        var redOk = _ghost.MaterialOverride == _matBlocked && _wireframe != null && _wireframe.MaterialOverride == _wireBlocked;
        var shadowOff = _ghost.CastShadow == GeometryInstance3D.ShadowCastingSetting.Off
            && _wireframe.CastShadow == GeometryInstance3D.ShadowCastingSetting.Off;
        return snapOk && redOk && shadowOff && _lastReadout.Contains("Wood Planks", StringComparison.Ordinal);
    }
}
