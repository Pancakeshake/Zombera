// GodotBaseBuildPreviewGhost.cs — G11 snapping build-placement preview hologram for Build Mode [B].
// Emerald green on a valid flat snap, crimson red when obstructed/steep. CastShadow = Off, zero per-frame allocations.
using Godot;

namespace Zombera.GodotSpike;

public sealed class GodotBaseBuildPreviewGhost
{
    private const float SnapCell = 1.0f;

    private MeshInstance3D _ghost;
    private StandardMaterial3D _matValid;
    private StandardMaterial3D _matBlocked;

    public bool Active { get; private set; }
    public bool LastValid { get; private set; }
    public Vector3 LastSnapped { get; private set; }

    public void Initialize(Node3D parent, Vector3 footprint)
    {
        if (parent == null || _ghost != null) return;
        _matValid = MakeHologram(new Color(0.16f, 0.92f, 0.36f, 0.42f));   // emerald
        _matBlocked = MakeHologram(new Color(0.94f, 0.16f, 0.18f, 0.42f)); // crimson
        _ghost = new MeshInstance3D
        {
            Name = "BuildPreviewGhost",
            Mesh = new BoxMesh { Size = footprint },
            CastShadow = GeometryInstance3D.ShadowCastingSetting.Off,
            MaterialOverride = _matValid,
            Visible = false,
        };
        parent.AddChild(_ghost);
    }

    public void SetActive(bool on)
    {
        Active = on;
        if (_ghost != null) _ghost.Visible = on;
    }

    // Snaps to the build grid and swaps to a cached material — no allocation per call.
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

    public bool SelfCheck(Node3D parent)
    {
        Initialize(parent, new Vector3(1f, 1f, 1f));
        SetActive(true);
        UpdatePreview(new Vector3(3.4f, 0f, -7.6f), true);
        var snapOk = LastSnapped.X == 3f && LastSnapped.Z == -8f && Active && _ghost.MaterialOverride == _matValid;
        UpdatePreview(new Vector3(3.4f, 0f, -7.6f), false);
        var redOk = _ghost.MaterialOverride == _matBlocked;
        var shadowOff = _ghost.CastShadow == GeometryInstance3D.ShadowCastingSetting.Off;
        return snapOk && redOk && shadowOff;
    }
}
