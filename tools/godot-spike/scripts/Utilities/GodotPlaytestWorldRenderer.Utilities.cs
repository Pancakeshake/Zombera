// Player-built electrical equipment and confirmed crop harvests in the live camp renderer.
using System;
using System.Collections.Generic;
using Godot;
using ZomberaOrchHub.WorldSim;
using ZomberaOrchHub.WorldSim.Playtest;

namespace Zombera.GodotSpike;

public sealed partial class GodotPlaytestWorldRenderer
{
    private sealed class PowerVisual
    {
        public Node3D Root;
        public MeshInstance3D LampHead;
        public OmniLight3D Light;
        public bool Diesel, Floodlight, LastLit, Powered;
        public float PulseDelay;
    }

    private const int LightBudget = 4;
    private readonly PowerVisual[] _closestLights = new PowerVisual[LightBudget];
    private readonly float[] _lightDistances = new float[LightBudget];
    private readonly SpotLight3D[] _spots = new SpotLight3D[LightBudget];
    private static readonly Vector3 ExhaustOutlet = new(-0.40f, 1.12f, 0.21f);
    private static readonly Vector3 FloodHead = new(0f, 3.55f, 0f);
    private static readonly Basis FloodAim = Basis.LookingAt(new Vector3(0f, -0.82f, 1f), Vector3.Up);
    private GodotUtilityParticles _utilityParticles;
    private CylinderMesh _exhaustPipe;
    private ShaderMaterial _utilitySteel;

    private void SyncPowerNodes(List<PlaytestPowerNodeDto> nodes, WorldTerrainSampler terrain)
    {
        _keepStrings.Clear();
        if (nodes != null)
            foreach (var node in nodes)
            {
                if (string.IsNullOrEmpty(node.Id)) continue;
                _keepStrings.Add(node.Id);
                if (!_powerNodes.TryGetValue(node.Id, out var vis))
                    _powerNodes[node.Id] = vis = CreatePowerVisual(node, terrain);
                vis.Powered = node.Online && node.Powered;
                if (!vis.Floodlight) SetUtilityLens(vis, vis.Powered);
            }
        PruneRemoved(_powerNodes, _keepStrings, _removeStrings, visual => visual.Root.QueueFree());
    }

    private PowerVisual CreatePowerVisual(PlaytestPowerNodeDto node, WorldTerrainSampler terrain)
    {
        var root = new Node3D { Name = $"PtPower_{node.Id}", Position = new Vector3(node.X, SampleY(terrain, node.X, node.Z), node.Z) };
        _root.AddChild(root);
        var vis = new PowerVisual { Root = root, Diesel = node.Kind is "generator" or "generator_large", Floodlight = node.Kind == "floodlight" };
        _utilitySteel ??= GD.Load<ShaderMaterial>("res://assets/shared_surface_library/Metal/steel_plate/steel_plate_rail.tres");
        if (vis.Diesel)
        {
            root.AddChild(new MeshInstance3D { Mesh = _genBoxMesh, MaterialOverride = _genMat, Position = new Vector3(0f, 0.425f, 0f), VisibilityRangeEnd = 65f });
            AddBox(root, new Vector3(1.26f, 0.10f, 0.87f), new Vector3(0f, 0.08f, 0f), _utilitySteel);
            for (int i = 0; i < 5; i++)
                AddBox(root, new Vector3(0.048f, 0.36f, 0.035f), new Vector3(-0.12f + i * 0.09f, 0.51f, 0.395f), _utilitySteel, false);
            _exhaustPipe ??= new CylinderMesh { TopRadius = 0.048f, BottomRadius = 0.052f, Height = 0.32f, RadialSegments = 10, Rings = 0, CapTop = false };
            root.AddChild(new MeshInstance3D { Name = "ExhaustStack", Mesh = _exhaustPipe, MaterialOverride = _utilitySteel, Position = ExhaustOutlet - Vector3.Up * 0.16f, VisibilityRangeEnd = 65f });
        }
        else
        {
            root.AddChild(new MeshInstance3D { Mesh = _poleMesh, MaterialOverride = _poleMat, Position = Vector3.Up * 1.75f, VisibilityRangeEnd = 65f });
            var mount = new Node3D { Position = FloodHead, Basis = vis.Floodlight ? FloodAim : Basis.Identity };
            root.AddChild(mount);
            if (vis.Floodlight) AddBox(mount, new Vector3(0.83f, 0.44f, 0.27f), Vector3.Zero, _utilitySteel);
            vis.LampHead = new MeshInstance3D { Name = "Lens", Mesh = _lampHeadMesh, MaterialOverride = _lampOffMat,
                Position = vis.Floodlight ? Vector3.Forward * 0.15f : Vector3.Zero, Scale = vis.Floodlight ? new Vector3(1.55f, 1.9f, 0.24f) : Vector3.One,
                CastShadow = GeometryInstance3D.ShadowCastingSetting.Off, VisibilityRangeEnd = 65f };
            mount.AddChild(vis.LampHead);
        }
        if (!vis.Floodlight)
        {
            vis.Light = new OmniLight3D { Position = Vector3.Up * (vis.Diesel ? 0.85f : 3.35f),
                LightColor = new Color(1f, 0.86f, 0.60f), LightEnergy = vis.Diesel ? 0.25f : 2f,
                OmniRange = vis.Diesel ? 1.55f : 10.5f, ShadowEnabled = false, Visible = false };
            root.AddChild(vis.Light);
        }
        return vis;
    }

    private void SetUtilityLens(PowerVisual visual, bool lit)
    {
        if (visual.LastLit == lit) return;
        visual.LastLit = lit;
        if (visual.Light != null) visual.Light.Visible = lit;
        if (visual.LampHead != null) visual.LampHead.MaterialOverride = lit ? _lampOnMat : _lampOffMat;
    }

    private void UpdateUtilityPresentation(float dt, float hour)
    {
        var night = 1f - Mathf.SmoothStep(5.4f, 6.8f, Mathf.PosMod(hour, 24f)) + Mathf.SmoothStep(17.7f, 19.2f, Mathf.PosMod(hour, 24f));
        var eye = _root.GetViewport()?.GetCamera3D();
        var focus = eye != null ? _root.ToLocal(eye.GlobalPosition) : new Vector3(_anchorXZ.X, 0f, _anchorXZ.Y);
        Array.Clear(_closestLights);
        Array.Fill(_lightDistances, float.PositiveInfinity);
        foreach (var vis in _powerNodes.Values)
        {
            var d2 = focus.DistanceSquaredTo(vis.Root.Position);
            if (vis.Diesel && vis.Powered && dt > 0f && d2 <= 70f * 70f) PulseExhaust(vis, dt);
            if (!vis.Floodlight) continue;
            var lit = vis.Powered && night > 0.01f;
            SetUtilityLens(vis, lit);
            if (lit && d2 < 80f * 80f) RankLight(vis, d2);
        }
        for (int i = 0; i < LightBudget; i++) UpdateSpot(i, night);
        if (dt > 0f)
        {
            _utilityParticles?.Tick(dt);
            TickCampActions(dt);
        }
    }

    private void RankLight(PowerVisual vis, float d2)
    {
        for (int i = 0; i < LightBudget; i++)
        {
            if (d2 >= _lightDistances[i]) continue;
            for (int j = LightBudget - 1; j > i; j--)
            {
                _closestLights[j] = _closestLights[j - 1];
                _lightDistances[j] = _lightDistances[j - 1];
            }
            _closestLights[i] = vis;
            _lightDistances[i] = d2;
            return;
        }
    }

    private void UpdateSpot(int i, float night)
    {
        var owner = _closestLights[i];
        var spot = _spots[i];
        if (owner == null)
        {
            if (spot != null) spot.Visible = false;
            return;
        }
        if (spot == null)
        {
            spot = new SpotLight3D { Name = $"CampFloodlight{i+1}", LightColor = new Color("ffe5bf"), SpotRange = 19f,
                SpotAngle = 37f, SpotAngleAttenuation = 1.6f, SpotAttenuation = 1.08f, ShadowEnabled = false,
                DistanceFadeEnabled = true, DistanceFadeBegin = 56f, DistanceFadeLength = 16f };
            _root.AddChild(spot);
            _spots[i] = spot;
        }
        spot.Transform = new Transform3D(FloodAim, owner.Root.Position + FloodHead + FloodAim * (Vector3.Forward * .20f));
        spot.LightEnergy = 14f * night;
        spot.Visible = true;
    }

    private void PulseExhaust(PowerVisual source, float dt)
    {
        source.PulseDelay -= dt;
        if (source.PulseDelay > 0f) return;
        _utilityParticles ??= new GodotUtilityParticles(_root);
        source.PulseDelay = _utilityParticles.Exhaust(source.Root.Position + ExhaustOutlet);
    }

    public void PresentHarvest(long plotId, string cropItemId)
    {
        if (_root == null || !_root.Visible || !_farmNodes.TryGetValue(plotId, out var plot)) return;
        _utilityParticles ??= new GodotUtilityParticles(_root);
        _utilityParticles.Harvest(plot.Root.Position, cropItemId);
    }

    internal void ClearUtilityPresentation()
    {
        _utilityParticles?.Clear();
        ClearCampActions();
        for (int i = 0; i < _spots.Length; i++)
            if (_spots[i]?.Visible == true) _spots[i].Visible = false;
    }
}

