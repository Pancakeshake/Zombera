// GodotStealthRingAndPipsRenderer.cs — Milestone G39 (Lane A15):
// 1) Sleek translucent 3D stealth crouch noise-ring ground indicator (1-draw MultiMesh, CastShadow=Off,
//    .SrgbToLinear() inline, idle-hidden when standing or in QA/menu mode, cyan/amber/crimson acoustics).
// 2) Overhead '?' (Suspicious) / '!' (Alerted) zombie awareness pips (1-draw MultiMesh, CastShadow=Off,
//    .SrgbToLinear() inline) facing the camera for nearby zombies inside FOV/hearing cones.

using System;
using System.Collections.Generic;
using Godot;

namespace Zombera.GodotSpike;

public sealed class GodotStealthRingAndPipsRenderer
{
    private const int RingSegments = 48;
    private const int MaxRingInstances = RingSegments * 2; // primary torus ring + loud echo wave
    private const int MaxPipBoxes = 160;
    private static readonly Aabb WorldBoundsAabb = new(new Vector3(-20000f, -500f, -20000f), new Vector3(40000f, 3000f, 40000f));

    private ZomberaMain _host;
    private MultiMesh _ringMm;
    private MultiMeshInstance3D _ringNode;
    private MultiMesh _pipMm;
    private MultiMeshInstance3D _pipNode;

    public bool IsRingVisible => _ringNode != null && GodotObject.IsInstanceValid(_ringNode) && _ringNode.Visible;
    public int RingVisibleInstances => _ringMm?.VisibleInstanceCount ?? 0;
    public int PipVisibleInstances => _pipMm?.VisibleInstanceCount ?? 0;
    public bool AllShadowless =>
        (_ringNode == null || _ringNode.CastShadow == GeometryInstance3D.ShadowCastingSetting.Off) &&
        (_pipNode == null || _pipNode.CastShadow == GeometryInstance3D.ShadowCastingSetting.Off);

    public void Initialize(ZomberaMain host)
    {
        if (host == null || _ringNode != null) return;
        _host = host;

        _ringMm = CreateMultiMesh(MaxRingInstances);
        _ringNode = CreateMultiMeshNode("G39StealthNoiseRing", _ringMm, alpha: true);
        _ringNode.Visible = false;
        host.AddChild(_ringNode);

        _pipMm = CreateMultiMesh(MaxPipBoxes);
        _pipNode = CreateMultiMeshNode("G39ZombieAwarenessPips", _pipMm, alpha: true);
        _pipNode.Visible = false;
        host.AddChild(_pipNode);
    }

    public void Dispose()
    {
        if (_ringNode != null && GodotObject.IsInstanceValid(_ringNode)) _ringNode.QueueFree();
        if (_pipNode != null && GodotObject.IsInstanceValid(_pipNode)) _pipNode.QueueFree();
        _ringNode = null; _ringMm = null;
        _pipNode = null; _pipMm = null;
    }

    public void SyncNoiseRing(
        Vector3 playerPos,
        float radiusM,
        bool showRing,
        bool gunshotPulse,
        float echoPhase01,
        float clockSec,
        StealthTransitionKind transition = StealthTransitionKind.None,
        float transitionPulse01 = 0f)
    {
        if (_ringMm == null || _ringNode == null || !GodotObject.IsInstanceValid(_ringNode)) return;
        if (!showRing || radiusM <= 0.1f)
        {
            _ringMm.VisibleInstanceCount = 0;
            _ringNode.Visible = false;
            return;
        }

        _ringNode.Visible = true;
        var baseCol = StealthModel.RingColorForTransition(transition, transitionPulse01, radiusM, gunshotPulse, clockSec);
        var idx = 0;
        var arcLen = MathF.Max(0.16f, (Mathf.Tau * radiusM / RingSegments) * 0.86f);
        var thickness = gunshotPulse || (transition == StealthTransitionKind.Spotted && transitionPulse01 > 0.1f)
            ? 0.14f : 0.085f;

        EmitGroundCircle(ref idx, playerPos, radiusM, arcLen, thickness, baseCol, 0.09f);

        // Secondary acoustic ripple (outward on loud/spotted, contracting settle pulse on hidden)
        if (gunshotPulse || radiusM > 4.2f || transitionPulse01 > 0.08f)
        {
            var isHiddenSettle = transition == StealthTransitionKind.Hidden && transitionPulse01 > 0.08f && !gunshotPulse;
            var rippleScale = isHiddenSettle
                ? (0.55f + 0.65f * transitionPulse01)
                : (0.45f + 0.65f * echoPhase01);
            var rippleR = MathF.Max(0.8f, radiusM * rippleScale);
            var rippleAlpha = isHiddenSettle
                ? baseCol.A * transitionPulse01 * 0.85f
                : baseCol.A * (1f - echoPhase01) * 0.72f;
            if (rippleAlpha > 0.04f)
            {
                var rippleArc = MathF.Max(0.14f, (Mathf.Tau * rippleR / RingSegments) * 0.70f);
                var rippleCol = new Color(baseCol.R, baseCol.G, baseCol.B, rippleAlpha);
                EmitGroundCircle(ref idx, playerPos, rippleR, rippleArc, 0.055f, rippleCol, 0.11f);
            }
        }

        _ringMm.VisibleInstanceCount = idx;
    }

    public void SyncAwarenessPips(
        IReadOnlyList<AlertedZombiePip> pips,
        bool showPips,
        float camYawRad,
        float clockSec)
    {
        if (_pipMm == null || _pipNode == null || !GodotObject.IsInstanceValid(_pipNode)) return;
        if (!showPips || pips == null || pips.Count == 0)
        {
            _pipMm.VisibleInstanceCount = 0;
            _pipNode.Visible = false;
            return;
        }

        _pipNode.Visible = true;
        var idx = 0;
        var faceRot = new Basis(Vector3.Up, camYawRad);
        for (var i = 0; i < pips.Count && idx + 5 <= MaxPipBoxes; i++)
        {
            var p = pips[i];
            if (p.State == AlertState.Unaware) continue;
            var bob = MathF.Sin(clockSec * 5.2f + i * 1.1f) * 0.06f;
            var anchor = p.WorldPos + new Vector3(0f, 2.38f + bob, 0f);
            if (p.State == AlertState.Alerted)
                EmitExclamationPip(ref idx, faceRot, anchor, clockSec, i);
            else
                EmitQuestionPip(ref idx, faceRot, anchor, p.Suspicion01);
        }

        _pipMm.VisibleInstanceCount = idx;
        _pipNode.Visible = idx > 0;
    }

    private void EmitGroundCircle(
        ref int idx, Vector3 center, float radiusM, float arcLen, float thickness, Color col, float yLift)
    {
        var terrain = _host?.WorldScene?.Terrain;
        for (var i = 0; i < RingSegments && idx < MaxRingInstances; i++)
        {
            var ang = Mathf.Tau * i / RingSegments;
            var wx = center.X + MathF.Cos(ang) * radiusM;
            var wz = center.Z + MathF.Sin(ang) * radiusM;
            var wy = terrain != null ? terrain.Sample(wx, wz) + yLift : center.Y + yLift;
            var tangentYaw = -ang;
            var basis = new Basis(Vector3.Up, tangentYaw) * Basis.FromScale(new Vector3(thickness, 0.025f, arcLen));
            _ringMm.SetInstanceTransform(idx, new Transform3D(basis, new Vector3(wx, wy, wz)));
            _ringMm.SetInstanceColor(idx, col.SrgbToLinear());
            idx++;
        }
    }

    // Crisp crimson '!' pip for Alerted zombies (pulsing vertical shaft + dot)
    private void EmitExclamationPip(ref int idx, Basis rot, Vector3 anchor, float clockSec, int salt)
    {
        var pulse = 0.85f + 0.15f * MathF.Sin(clockSec * 9.0f + salt);
        var col = new Color(0.96f, 0.20f, 0.26f, 0.95f);
        var accent = new Color(1.0f, 0.86f, 0.42f, 0.90f);
        PushPipBox(ref idx, rot, anchor + new Vector3(0f, 0.36f, 0f), new Vector3(0.13f * pulse, 0.44f * pulse, 0.08f), col);
        PushPipBox(ref idx, rot, anchor + new Vector3(0f, 0.02f, 0f), new Vector3(0.13f * pulse, 0.13f * pulse, 0.08f), accent);
    }

    // Crisp amber '?' pip for Suspicious zombies (hook cap + side curve + stem + dot)
    private void EmitQuestionPip(ref int idx, Basis rot, Vector3 anchor, float suspicion01)
    {
        var alpha = Math.Clamp(0.55f + suspicion01 * 0.45f, 0.55f, 0.96f);
        var col = new Color(0.95f, 0.69f, 0.22f, alpha);
        PushPipBox(ref idx, rot, anchor + rot * new Vector3(0f, 0.52f, 0f), new Vector3(0.30f, 0.10f, 0.08f), col);
        PushPipBox(ref idx, rot, anchor + rot * new Vector3(0.11f, 0.39f, 0f), new Vector3(0.10f, 0.20f, 0.08f), col);
        PushPipBox(ref idx, rot, anchor + rot * new Vector3(0.02f, 0.25f, 0f), new Vector3(0.18f, 0.10f, 0.08f), col);
        PushPipBox(ref idx, rot, anchor + rot * new Vector3(0f, 0.03f, 0f), new Vector3(0.12f, 0.12f, 0.08f), col);
    }

    private void PushPipBox(ref int idx, Basis rot, Vector3 pos, Vector3 size, Color col)
    {
        if (idx >= MaxPipBoxes) return;
        _pipMm.SetInstanceTransform(idx, new Transform3D(rot * Basis.FromScale(size), pos));
        _pipMm.SetInstanceColor(idx, col.SrgbToLinear());
        idx++;
    }

    private static MultiMesh CreateMultiMesh(int capacity)
    {
        var mm = new MultiMesh
        {
            TransformFormat = MultiMesh.TransformFormatEnum.Transform3D,
            UseColors = true,
            InstanceCount = capacity,
            VisibleInstanceCount = 0,
            Mesh = new BoxMesh { Size = Vector3.One }
        };
        RenderingServer.MultimeshSetCustomAabb(mm.GetRid(), WorldBoundsAabb);
        return mm;
    }

    private static MultiMeshInstance3D CreateMultiMeshNode(string name, MultiMesh mm, bool alpha) =>
        new()
        {
            Name = name,
            Multimesh = mm,
            CustomAabb = WorldBoundsAabb,
            ExtraCullMargin = 16384f,
            IgnoreOcclusionCulling = true,
            CastShadow = GeometryInstance3D.ShadowCastingSetting.Off,
            MaterialOverride = new StandardMaterial3D
            {
                VertexColorUseAsAlbedo = true,
                ShadingMode = BaseMaterial3D.ShadingModeEnum.Unshaded,
                Transparency = alpha ? BaseMaterial3D.TransparencyEnum.Alpha : BaseMaterial3D.TransparencyEnum.Disabled,
                CullMode = BaseMaterial3D.CullModeEnum.Disabled
            }
        };
}
