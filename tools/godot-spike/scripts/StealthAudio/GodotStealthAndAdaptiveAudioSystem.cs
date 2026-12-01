// GodotStealthAndAdaptiveAudioSystem.cs — Milestone G39.
// Stance-driven noise ring, surface footstep classification, and an adaptive music
// crossfader. Pure logic is headless-safe; the ground ring renders only when a display
// is present. Audio emission is a deliberate headless no-op (see notes below).
using Godot;
using System.Collections.Generic;

namespace Zombera.GodotSpike;

public sealed record StealthAudioSelfTestResult(
    bool Ok, bool CrouchNoiseOk, bool VisionConeOk, int Surfaces, bool MusicStatesOk)
{
    public string FormatSmokeLine() =>
        $"[StealthAudio] SelfTest={(Ok ? "PASS" : "FAIL")} CrouchNoiseOk={CrouchNoiseOk} " +
        $"VisionConeOk={VisionConeOk} Surfaces={Surfaces} MusicStatesOk={MusicStatesOk}";
}

public sealed class GodotStealthAndAdaptiveAudioSystem
{
    private ZomberaMain _host;
    private bool _isHeadless = true;

    public PlayerStance CurrentStance { get; private set; } = PlayerStance.Standing;
    public NoiseRing CurrentNoise { get; private set; } = NoiseRing.ForStance(PlayerStance.Standing);
    public SurfaceType CurrentSurface { get; private set; } = SurfaceType.Grass;
    public FootstepProfile CurrentFootstep => StealthModel.Footstep(CurrentSurface);
    public MusicState MusicTarget { get; private set; } = MusicState.Calm;

    // Live crossfade weights (0..1); audio bridge reads these when wired.
    private float _wCalm = 1f, _wTension, _wCombat, _wHorde;
    public (float Calm, float Tension, float Combat, float Horde) MusicWeights =>
        (_wCalm, _wTension, _wCombat, _wHorde);

    private MeshInstance3D _ringNode;
    private ImmediateMesh _ringMesh;

    public void Initialize(ZomberaMain host)
    {
        _host = host;
        _isHeadless = string.Equals(DisplayServer.GetName(), "headless", System.StringComparison.OrdinalIgnoreCase);
    }

    // [C] toggles crouch/sneak <-> standing: 0.55x speed, 3x quieter ring, 0.6x zombie sight.
    public void ToggleCrouch()
    {
        CurrentStance = CurrentStance == PlayerStance.Crouched ? PlayerStance.Standing : PlayerStance.Crouched;
        CurrentNoise = NoiseRing.ForStance(CurrentStance);
    }

    public void SetStance(PlayerStance stance)
    {
        CurrentStance = stance;
        CurrentNoise = NoiseRing.ForStance(stance);
    }

    public void Tick(float dt)
    {
        CurrentNoise = NoiseRing.ForStance(CurrentStance);

        if (_host != null)
            CurrentSurface = SampleSurfaceAt(_host.GlobalPosition);

        // Live threat read is best-effort: only outbreak heat is cheap to sample here, so
        // alerted-count stays 0 and heat drives Calm/Tension/Horde. The self-test covers the
        // full Calm->Tension->Combat->Horde ladder with synthetic threat data.
        float heat = Mathf.Clamp(_host?.OutbreakHeatmap?.GetHeatmapSnapshot().PeakHeat ?? 0f, 0f, 1f);
        AdvanceMusic(StealthModel.SelectMusic(0, 999f, heat), dt);

        if (!_isHeadless)
            UpdateRing();
    }

    // Surface under a world point from road proximity + a crude waterline test.
    // shortcut: interior floor detection omitted (interior=false); upgrade when interior
    // bounds are exposed on the world scene.
    public SurfaceType SampleSurfaceAt(Vector3 pos)
    {
        bool onRoad = false, dirt = false;
        var scene = _host?.WorldScene;
        if (scene != null)
        {
            List<Zombera.World.Roads.RoadPolyline> near = scene.QueryPolylinesNear(pos.X, pos.Z, 4f);
            if (near.Count > 0) { onRoad = true; dirt = near[0].isDirtTrack; }
        }
        bool water = pos.Y < -0.2f;
        return StealthModel.ClassifySurface(interior: false, water, onRoad, dirt, hardFloor: false);
    }

    private void AdvanceMusic(MusicState target, float dt)
    {
        MusicTarget = target;
        float k = Mathf.Clamp(dt * 1.5f, 0f, 1f); // ~0.67s crossfade
        _wCalm = Mathf.Lerp(_wCalm, target == MusicState.Calm ? 1f : 0f, k);
        _wTension = Mathf.Lerp(_wTension, target == MusicState.Tension ? 1f : 0f, k);
        _wCombat = Mathf.Lerp(_wCombat, target == MusicState.Combat ? 1f : 0f, k);
        _wHorde = Mathf.Lerp(_wHorde, target == MusicState.Horde ? 1f : 0f, k);
    }

    // Crisp ground noise ring around the player (display builds only).
    private void UpdateRing()
    {
        if (_host == null) return;
        if (_ringNode == null)
        {
            _ringMesh = new ImmediateMesh();
            _ringNode = new MeshInstance3D { Name = "G39NoiseRing", Mesh = _ringMesh };
            _ringNode.MaterialOverride = new StandardMaterial3D
            {
                ShadingMode = BaseMaterial3D.ShadingModeEnum.Unshaded,
                Transparency = BaseMaterial3D.TransparencyEnum.Alpha,
                AlbedoColor = new Color(0.2f, 0.9f, 1f, 0.5f).SrgbToLinear(),
            };
            _host.AddChild(_ringNode);
        }

        float r = CurrentNoise.RadiusM;
        var c = _host.GlobalPosition;
        _ringMesh.ClearSurfaces();
        _ringMesh.SurfaceBegin(Mesh.PrimitiveType.LineStrip);
        const int seg = 48;
        for (int i = 0; i <= seg; i++)
        {
            float a = Mathf.Tau * i / seg;
            _ringMesh.SurfaceAddVertex(new Vector3(c.X + Mathf.Cos(a) * r, c.Y + 0.05f, c.Z + Mathf.Sin(a) * r));
        }
        _ringMesh.SurfaceEnd();
    }

    public void Dispose()
    {
        _ringNode?.QueueFree();
        _ringNode = null;
        _ringMesh = null;
    }

    public StealthAudioSelfTestResult RunHeadlessSelfTest()
    {
        // 1) Crouch noise reduction: 2.5m < 7.5m < 18m.
        float cr = StealthModel.NoiseRadius(PlayerStance.Crouched);
        float wk = StealthModel.NoiseRadius(PlayerStance.Standing);
        float sp = StealthModel.NoiseRadius(PlayerStance.Sprinting);
        bool crouchNoiseOk = cr < wk && wk < sp
            && Mathf.IsEqualApprox(cr, 2.5f) && Mathf.IsEqualApprox(wk, 7.5f) && Mathf.IsEqualApprox(sp, 18f);

        // 2) Vision cone + hearing: front in-cone seen, back/side missed; walk heard, crouch not.
        var z = new ZombiePerception();
        var eye = Vector3.Zero;
        var facing = Vector3.Forward; // -Z
        bool seesFront = z.CanSee(eye, facing, new Vector3(0, 0, -5), 1f);
        bool missesBack = !z.CanSee(eye, facing, new Vector3(0, 0, 5), 1f);
        bool missesSide = !z.CanSee(eye, facing, new Vector3(10, 0, 0), 1f); // outside 110° half-cone
        bool crouchHides = !z.CanSee(eye, facing, new Vector3(0, 0, -12), StealthModel.DetectionRangeMul(PlayerStance.Crouched));
        bool hearsWalk = z.CanHear(eye, new Vector3(0, 0, 5), wk);
        bool missesCrouch = !z.CanHear(eye, new Vector3(0, 0, 5), cr);
        bool visionConeOk = seesFront && missesBack && missesSide && crouchHides && hearsWalk && missesCrouch;

        // 3) Surface classification across 5 distinct surfaces.
        var surfaces = new HashSet<SurfaceType>
        {
            StealthModel.ClassifySurface(false, false, true, false, false),  // Asphalt
            StealthModel.ClassifySurface(false, false, false, false, false), // Grass
            StealthModel.ClassifySurface(true, false, false, false, true),   // CeramicTile
            StealthModel.ClassifySurface(false, false, true, true, false),   // Gravel
            StealthModel.ClassifySurface(false, true, false, false, false),  // Water
        };
        int surfaceCount = surfaces.Count;

        // 4) Adaptive music ladder Calm -> Tension -> Combat -> Horde.
        bool musicStatesOk =
            StealthModel.SelectMusic(0, 999f, 0f) == MusicState.Calm &&
            StealthModel.SelectMusic(0, 999f, 0.4f) == MusicState.Tension &&
            StealthModel.SelectMusic(2, 8f, 0.4f) == MusicState.Combat &&
            StealthModel.SelectMusic(7, 5f, 0.9f) == MusicState.Horde;

        bool ok = crouchNoiseOk && visionConeOk && surfaceCount >= 4 && musicStatesOk;
        return new StealthAudioSelfTestResult(ok, crouchNoiseOk, visionConeOk, surfaceCount, musicStatesOk);
    }
}
