// GodotGameStartApplier.cs — Applies a ResolvedGameStart into live gameplay (player/squad
// grounded spawn, starting cash & supplies, owned-home minimap & 3D beacon, parked owned
// vehicle visuals, K9 companion visual, and WorldSaveArchive restoration).

using System;
using System.Collections.Generic;
using System.Text.Json;
using Godot;
using ZomberaOrchHub.WorldSim;
using ZomberaOrchHub.WorldSim.Playtest;

namespace Zombera.GodotSpike
{
    public sealed class GodotGameStartApplier
    {
        private static readonly Color SedanColor = new(0.24f, 0.36f, 0.52f);
        private static readonly Color SuvColor = new(0.22f, 0.32f, 0.25f);
        private static readonly Color Estate4x4Color = new(0.62f, 0.16f, 0.18f);
        private static readonly Color HomeBeaconColor = new(0.20f, 0.94f, 0.58f, 0.92f);

        private Node3D _visualRoot;
        private ResolvedGameStart _activeStart;

        public ResolvedGameStart ActiveGameStart => _activeStart;

        public void Initialize(Node3D parent)
        {
            if (parent == null || _visualRoot != null) return;
            _visualRoot = new Node3D { Name = "ActiveGameStartVisuals" };
            _visualRoot.TreeExiting += ClearVisuals;
            parent.AddChild(_visualRoot);
        }

        public void SetVisualsHidden(bool hidden)
        {
            if (_visualRoot != null && GodotObject.IsInstanceValid(_visualRoot))
                _visualRoot.Visible = !hidden;
        }

        public void ClearVisuals()
        {
            if (_visualRoot == null || !GodotObject.IsInstanceValid(_visualRoot)) return;
            for (var i = _visualRoot.GetChildCount() - 1; i >= 0; i--)
            {
                var ch = _visualRoot.GetChild(i);
                _visualRoot.RemoveChild(ch);
                ch.QueueFree();
            }
        }

        public ResolvedGameStart Apply(
            ResolvedGameStart start,
            ZomberaMain host,
            GodotPlaytestController playtestCtrl,
            bool focusCamera = true)
        {
            if (start == null) return null;
            _activeStart = start;

            var simHost = host?.SimHost;
            if (simHost != null)
            {
                simHost.Step(new GameSimStepRequest
                {
                    Ticks = 2,
                    FocusMode = "camera",
                    FocusX = start.SpawnX,
                    FocusZ = start.SpawnZ,
                    TeleportPlayerX = start.SpawnX,
                    TeleportPlayerZ = start.SpawnZ
                });
                ApplyStartingCashAndSupplies(simHost, start);
            }

            if (focusCamera && host?.CameraController != null)
            {
                var focusX = start.OwnsHome ? (start.SpawnX * 0.55f + start.OwnedBuildingX * 0.45f) : start.SpawnX;
                var focusZ = start.OwnsHome ? (start.SpawnZ * 0.55f + start.OwnedBuildingZ * 0.45f) : start.SpawnZ;
                host.CameraController.JumpTo(new Vector2(focusX, focusZ), start.OwnsHome ? 24f : 20f);
            }

            host?.TacticalMinimap?.SetOwnedHomeMarker(
                start.OwnsHome ? new Vector2(start.OwnedBuildingX, start.OwnedBuildingZ) : null);

            RebuildStartVisuals(start, host);
            playtestCtrl?.SyncWorldRendererNow();
            return start;
        }

        public void RestoreFromSave(ResolvedGameStart savedStart, ZomberaMain host, GodotPlaytestController playtestCtrl)
        {
            if (savedStart == null) return;
            _activeStart = savedStart;
            host?.TacticalMinimap?.SetOwnedHomeMarker(
                savedStart.OwnsHome ? new Vector2(savedStart.OwnedBuildingX, savedStart.OwnedBuildingZ) : null);
            RebuildStartVisuals(savedStart, host);
            playtestCtrl?.SyncWorldRendererNow();
        }

        private static void ApplyStartingCashAndSupplies(GameSimWorldHost simHost, ResolvedGameStart start)
        {
            var snap = simHost.GetPlaytestState();
            var currentCash = snap?.Inventory?.Cash ?? 0;
            var delta = start.StartingCash - currentCash;
            if (delta > 0)
            {
                simHost.ExecutePlaytestAction(new PlaytestActionRequest
                {
                    Action = "inventory.give",
                    Args = new Dictionary<string, JsonElement>
                    {
                        ["itemId"] = JsonSerializer.SerializeToElement("currency_cash"),
                        ["qty"] = JsonSerializer.SerializeToElement(delta)
                    }
                });
            }
        }

        private void RebuildStartVisuals(ResolvedGameStart start, ZomberaMain host)
        {
            ClearVisuals();
            if (_visualRoot == null || !GodotObject.IsInstanceValid(_visualRoot)) return;
            _visualRoot.Visible = host?.HideHud != true;

            var terrain = host?.WorldScene?.Terrain;
            var sampler = (host?.Subsystems?.ActorSystem as GodotRealActorSystem)?.WalkableSurface;

            if (start.OwnsHome && start.OwnedBuildingIndex >= 0)
                SpawnHomeMarker(start, SampleY(terrain, sampler, start.SpawnX, start.SpawnZ, start.SpawnY));

            if (start.OwnedVehicles != null)
            {
                for (var i = 0; i < start.OwnedVehicles.Count; i++)
                {
                    var v = start.OwnedVehicles[i];
                    var vy = SampleY(terrain, sampler, v.X, v.Z, v.Y);
                    SpawnOwnedVehicleMesh(v, vy);
                }
            }

            if (start.HasDogCompanion)
            {
                var dx = start.SpawnX + 1.45f;
                var dz = start.SpawnZ + 0.85f;
                SpawnK9CompanionMarker(dx, SampleY(terrain, sampler, dx, dz, start.SpawnY), dz);
            }
        }

        private void SpawnHomeMarker(ResolvedGameStart start, float groundY)
        {
            var homeRoot = new Node3D { Name = "OwnedHomeBeacon", Position = new Vector3(start.SpawnX, groundY + 0.08f, start.SpawnZ) };
            var mat = new StandardMaterial3D
            {
                AlbedoColor = HomeBeaconColor, ShadingMode = BaseMaterial3D.ShadingModeEnum.Unshaded,
                Transparency = BaseMaterial3D.TransparencyEnum.Alpha, CullMode = BaseMaterial3D.CullModeEnum.Disabled
            };
            homeRoot.AddChild(new MeshInstance3D
            {
                Name = "HomeThresholdRing",
                Mesh = new TorusMesh { InnerRadius = 0.72f, OuterRadius = 0.92f, Rings = 20, RingSegments = 8 },
                MaterialOverride = mat, CastShadow = GeometryInstance3D.ShadowCastingSetting.Off
            });
            homeRoot.AddChild(new Label3D
            {
                Name = "HomeLabel", Text = $"OWNED HOME · {start.TownName.ToUpperInvariant()}",
                Position = new Vector3(0f, 2.75f, 0f), Billboard = BaseMaterial3D.BillboardModeEnum.Enabled,
                FixedSize = true, PixelSize = 0.00070f, FontSize = 32, OutlineSize = 9,
                Modulate = new Color(0.24f, 0.96f, 0.62f, 1f), OutlineModulate = new Color(0.04f, 0.04f, 0.06f, 1f),
                NoDepthTest = true, Shaded = false
            });
            _visualRoot.AddChild(homeRoot);
        }

        private void SpawnOwnedVehicleMesh(ResolvedOwnedVehicle v, float groundY)
        {
            var isSuv = v.VehicleClass.Contains("SUV", StringComparison.OrdinalIgnoreCase);
            var is4x4 = v.VehicleClass.Contains("4x4", StringComparison.OrdinalIgnoreCase);
            var bodyCol = is4x4 ? Estate4x4Color : (isSuv ? SuvColor : SedanColor);
            var len = is4x4 ? 4.85f : (isSuv ? 4.55f : 4.25f);
            var wid = is4x4 ? 2.02f : (isSuv ? 1.92f : 1.80f);
            var hgt = is4x4 ? 0.95f : (isSuv ? 0.88f : 0.72f);

            var root = new Node3D
            {
                Name = $"OwnedVehicle_{v.VehicleIndex}_{v.VehicleClass}",
                Position = new Vector3(v.X, groundY, v.Z),
                Rotation = new Vector3(0f, v.YawRad, 0f)
            };
            var bodyMat = new StandardMaterial3D { AlbedoColor = bodyCol, Roughness = 0.34f, Metallic = 0.42f };
            var cabinMat = new StandardMaterial3D { AlbedoColor = new Color(0.10f, 0.13f, 0.18f), Roughness = 0.18f, Metallic = 0.25f };
            var wheelMat = new StandardMaterial3D { AlbedoColor = new Color(0.08f, 0.08f, 0.09f), Roughness = 0.88f };

            root.AddChild(new MeshInstance3D { Mesh = new BoxMesh { Size = new Vector3(wid, hgt, len) }, MaterialOverride = bodyMat, Position = new Vector3(0f, 0.36f + hgt * 0.5f, 0f) });
            root.AddChild(new MeshInstance3D { Mesh = new BoxMesh { Size = new Vector3(wid * 0.86f, 0.62f, len * (isSuv || is4x4 ? 0.64f : 0.48f)) }, MaterialOverride = cabinMat, Position = new Vector3(0f, 0.36f + hgt + 0.28f, -0.15f) });
            var wheelMesh = new CylinderMesh { TopRadius = 0.36f, BottomRadius = 0.36f, Height = 0.24f, RadialSegments = 12 };
            float[] wx = { -wid * 0.46f, wid * 0.46f };
            float[] wz = { -len * 0.31f, len * 0.31f };
            for (var ix = 0; ix < 2; ix++)
                for (var iz = 0; iz < 2; iz++)
                    root.AddChild(new MeshInstance3D { Mesh = wheelMesh, MaterialOverride = wheelMat, Position = new Vector3(wx[ix], 0.36f, wz[iz]), Rotation = new Vector3(0f, 0f, Mathf.Pi * 0.5f) });

            root.AddChild(new Label3D
            {
                Text = $"{v.VehicleClass.ToUpperInvariant()} ({v.FuelPct}% FUEL)",
                Position = new Vector3(0f, 2.25f, 0f), Billboard = BaseMaterial3D.BillboardModeEnum.Enabled,
                FixedSize = true, PixelSize = 0.00062f, FontSize = 28, OutlineSize = 8,
                Modulate = new Color(0.98f, 0.84f, 0.34f, 1f), OutlineModulate = new Color(0.04f, 0.04f, 0.06f, 1f),
                NoDepthTest = true, Shaded = false
            });
            _visualRoot.AddChild(root);
        }

        private void SpawnK9CompanionMarker(float x, float y, float z)
        {
            var dog = new Node3D { Name = "K9Companion", Position = new Vector3(x, y, z) };
            var fur = new StandardMaterial3D { AlbedoColor = new Color(0.46f, 0.33f, 0.20f), Roughness = 0.82f };
            dog.AddChild(new MeshInstance3D { Mesh = new BoxMesh { Size = new Vector3(0.32f, 0.34f, 0.72f) }, MaterialOverride = fur, Position = new Vector3(0f, 0.46f, 0f) });
            dog.AddChild(new MeshInstance3D { Mesh = new BoxMesh { Size = new Vector3(0.24f, 0.24f, 0.30f) }, MaterialOverride = fur, Position = new Vector3(0f, 0.68f, 0.36f) });
            dog.AddChild(new Label3D
            {
                Text = "K9 COMPANION", Position = new Vector3(0f, 1.25f, 0f),
                Billboard = BaseMaterial3D.BillboardModeEnum.Enabled, FixedSize = true, PixelSize = 0.00060f,
                FontSize = 26, OutlineSize = 8, Modulate = new Color(0.98f, 0.78f, 0.36f, 1f),
                OutlineModulate = new Color(0.04f, 0.04f, 0.06f, 1f), NoDepthTest = true, Shaded = false
            });
            _visualRoot.AddChild(dog);
        }

        private static float SampleY(WorldTerrainSampler terrain, GodotWalkableSurfaceSampler sampler, float x, float z, float fallback) =>
            sampler != null ? sampler.SampleGroundY(terrain, x, z) : (terrain != null ? terrain.Sample(x, z) : fallback);
    }
}
