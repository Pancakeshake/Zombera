// GodotGameStartApplier.cs — Applies a ResolvedGameStart into live gameplay (player/squad
// grounded spawn, starting cash & supplies, owned-home minimap marker, brief top-right
// spawn toast banner, grounded front driveway concrete pad, parked owned vehicle visuals,
// K9 companion visual, and WorldSaveArchive restoration).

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
        private Node3D _visualRoot;
        private GodotSpawnBannerToast _spawnBanner;
        private ResolvedGameStart _activeStart;

        public ResolvedGameStart ActiveGameStart => _activeStart;

        public void Initialize(Node3D parent)
        {
            if (parent == null || _visualRoot != null) return;
            _visualRoot = new Node3D { Name = "ActiveGameStartVisuals" };
            _visualRoot.TreeExiting += ClearVisuals;
            parent.AddChild(_visualRoot);

            if (parent is ZomberaMain host)
            {
                GodotGameStartWorldResolver.ConfigureSceneJsonPath(host.AssetPaths?.SceneJsonPath,host.WorldScene?.Buildings);
                _spawnBanner = new GodotSpawnBannerToast();
                _spawnBanner.Initialize(host);
            }
        }

        public void SetVisualsHidden(bool hidden)
        {
            if (_visualRoot != null && GodotObject.IsInstanceValid(_visualRoot))
                _visualRoot.Visible = !hidden;
            if (hidden) _spawnBanner?.HideNow();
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
            GodotGameStartWorldResolver.ConfigureSceneJsonPath(host?.AssetPaths?.SceneJsonPath,host?.WorldScene?.Buildings);

            if (start.OwnsHome && start.OwnedBuildingIndex >= 0)
                ResolveOwnedHomeInteriorSpawn(start, host);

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

            RebuildStartVisuals(start, host, playtestCtrl);
            ShowSpawnBannerToast(start, host, playtestCtrl);
            playtestCtrl?.SyncWorldRendererNow();
            if (start.OwnsHome && host?.Subsystems?.ActorSystem?.PlayerRoot is { } pr && GodotObject.IsInstanceValid(pr))
                pr.GlobalPosition = new Vector3(start.SpawnX, start.SpawnY, start.SpawnZ);
            return start;
        }

        public void RestoreFromSave(ResolvedGameStart savedStart, ZomberaMain host, GodotPlaytestController playtestCtrl)
        {
            if (savedStart == null) return;
            _activeStart = savedStart;
            GodotGameStartWorldResolver.ConfigureSceneJsonPath(host?.AssetPaths?.SceneJsonPath,host?.WorldScene?.Buildings);
            host?.TacticalMinimap?.SetOwnedHomeMarker(
                savedStart.OwnsHome ? new Vector2(savedStart.OwnedBuildingX, savedStart.OwnedBuildingZ) : null);
            RebuildStartVisuals(savedStart, host, playtestCtrl);
            ShowSpawnBannerToast(savedStart, host, playtestCtrl);
            playtestCtrl?.SyncWorldRendererNow();
        }

        private void ShowSpawnBannerToast(ResolvedGameStart start, ZomberaMain host, GodotPlaytestController playtestCtrl)
        {
            if (_spawnBanner == null) return;
            var seedId = playtestCtrl?.WorldConfig?.SeedId ?? host?.SimHost?.GetPlaytestState()?.SeedId ?? "seed-1";
            var town = GodotTownNameResolver.ResolveDisplayName(seedId, start.TownName, 0);
            var title = start.OwnsHome
                ? $"OWNED HOME · {town.ToUpperInvariant()}"
                : $"ARRIVAL · {town.ToUpperInvariant()}";

            string subtitle;
            if (!start.OwnsHome)
                subtitle = "Survive & scavenge";
            else if (start.OwnedVehicles is { Count: > 1 })
                subtitle = $"{start.OwnedVehicles.Count} vehicles parked out front · {start.OwnedVehicles[0].FuelPct}% Fuel";
            else if (start.OwnedVehicles is { Count: 1 })
                subtitle = $"{start.OwnedVehicles[0].VehicleClass} parked in front driveway · {start.OwnedVehicles[0].FuelPct}% Fuel";
            else
                subtitle = "Survive & scavenge";

            _spawnBanner.ShowToast(title, subtitle, start.OwnsHome);
        }

        private static void ApplyStartingCashAndSupplies(GameSimWorldHost simHost, ResolvedGameStart start)
        {
            var snap = simHost.GetPlaytestState();
            var currentCash = snap?.Inventory?.Cash ?? 0;
            var delta = start.StartingCash - currentCash;
            if (delta <= 0) return;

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

        private void RebuildStartVisuals(ResolvedGameStart start, ZomberaMain host, GodotPlaytestController playtestCtrl)
        {
            ClearVisuals();
            playtestCtrl?.WorldRenderer?.ClearStarterVehicles(playtestCtrl?.DriveController);
            if (_visualRoot == null || !GodotObject.IsInstanceValid(_visualRoot)) return;
            _visualRoot.Visible = host?.HideHud != true;

            var terrain = host?.WorldScene?.Terrain;
            var sampler = (host?.Subsystems?.ActorSystem as GodotRealActorSystem)?.WalkableSurface;

            if (start.OwnedVehicles != null)
            {
                for (var i = 0; i < start.OwnedVehicles.Count; i++)
                {
                    var v = start.OwnedVehicles[i];
                    var vy = SampleY(terrain, sampler, v.X, v.Z, v.Y);
                    if (playtestCtrl?.WorldRenderer != null)
                    {
                        if (TryComputeFrontDrivewayPad(host?.WorldScene, start, v, out var pad))
                            playtestCtrl.WorldRenderer.AddStarterDrivewayPad(in pad);
                        if (i == 0) playtestCtrl.WorldRenderer.RegisterStarterVehicle(v, vy, playtestCtrl.DriveController);
                        else playtestCtrl.WorldRenderer.AddExtraParkedVehicle(v, vy);
                    }
                    else SpawnFallbackGlbVehicle(host, v, vy);
                }
            }

            if (start.HasDogCompanion)
            {
                var dx = start.SpawnX + 1.45f;
                var dz = start.SpawnZ + 0.85f;
                var dy = SampleY(terrain, sampler, dx, dz, start.SpawnY);
                if (host?.Subsystems?.InteriorSystem is GodotInteriorDresser dresser
                    && dresser.TryGetActiveInteriorFloorY(dx, dz, out var k9FloorY) && k9FloorY > dy)
                    dy = k9FloorY;
                SpawnK9CompanionMarker(dx, dy, dz);
            }
        }

        private static bool TryComputeFrontDrivewayPad(
            LoadedWorldSimScene scene, ResolvedGameStart start, ResolvedOwnedVehicle vehicle, out ResolvedDrivewayPad pad)
        {
            pad = default;
            if (start == null || vehicle == null) return false;

            var home = start.OwnsHome && GodotGameStartWorldResolver.TryFindSelectedBuilding(scene?.Buildings, start.OwnedBuildingIndex, out var bIdx)
                ? scene.Buildings[bIdx]
                : new WorldSimBuildingMeta
                {
                    X = start.OwnedBuildingX, Y = start.OwnedBuildingY, Z = start.OwnedBuildingZ,
                    Width = MathF.Max(4f, start.OwnedBuildingWidth), Depth = MathF.Max(4f, start.OwnedBuildingDepth)
                };

            var fw = GodotGameStartWorldResolver.ResolveFrontWallAndRoad(scene, home);
            float vfx = MathF.Sin(vehicle.YawRad), vfz = MathF.Cos(vehicle.YawRad);
            float relX = vehicle.X - fw.WallMidX, relZ = vehicle.Z - fw.WallMidZ;
            float alongN = relX * fw.Nx + relZ * fw.Nz, alongT = relX * fw.Tx + relZ * fw.Tz;
            var alignedWithDriveway = fw.HasRoad && MathF.Abs(vfx * fw.Nx + vfz * fw.Nz) >= 0.65f
                && alongN >= 1.5f && alongN <= fw.WallToRoadEdge + 4.2f && MathF.Abs(alongT) <= fw.HalfSpan + 6.5f;

            if (!alignedWithDriveway)
            {
                if (!fw.HasRoad || alongN < fw.WallToRoadEdge - 0.25f)
                { pad = new ResolvedDrivewayPad(true, vehicle.X, vehicle.Z, vfx, vfz, 3.3f, 5.8f, IsCurbParallel: true); return true; }
                if (fw.WallToRoadEdge < 1.8f) return false;
                float apronLen = Math.Clamp(fw.WallToRoadEdge + 0.35f, 1.8f, 5.4f), midA = apronLen * 0.5f + 0.35f;
                float clampedT = Math.Clamp(alongT, -fw.HalfSpan, fw.HalfSpan);
                pad = new ResolvedDrivewayPad(true, fw.WallMidX + fw.Tx * clampedT + fw.Nx * midA, fw.WallMidZ + fw.Tz * clampedT + fw.Nz * midA, fw.Nx, fw.Nz, 2.8f, apronLen, IsCurbParallel: true);
                return true;
            }

            float sStart = MathF.Max(0.45f, MathF.Min(alongN - 2.65f, 0.95f));
            float sEnd = MathF.Max(alongN + 2.65f, fw.WallToRoadEdge + 0.55f);
            TrimDrivewaySpanAgainstFences(in fw, alongT, alongN, MathF.Atan2(fw.Nx, fw.Nz), ref sStart, ref sEnd);
            var midS = (sStart + sEnd) * 0.5f;
            pad = new ResolvedDrivewayPad(
                true,
                fw.WallMidX + fw.Tx * alongT + fw.Nx * midS,
                fw.WallMidZ + fw.Tz * alongT + fw.Nz * midS,
                fw.Nx, fw.Nz, 3.45f, Math.Clamp(sEnd - sStart, 5.1f, 20.0f), IsCurbParallel: false);
            return true;
        }

        private static void TrimDrivewaySpanAgainstFences(
            in FrontWallInfo fw, float alongT, float carN, float driveYaw, ref float sStart, ref float sEnd)
        {
            while (sStart < carN - 2.55f)
            {
                float mid = (sStart + sEnd) * 0.5f, halfL = (sEnd - sStart) * 0.5f;
                if (!GodotGameStartWorldResolver.DoesObbHitAnyFence(fw.WallMidX + fw.Tx * alongT + fw.Nx * mid, fw.WallMidZ + fw.Tz * alongT + fw.Nz * mid, driveYaw, 1.72f, halfL, 0.15f)) break;
                sStart += 0.6f;
            }
            while (sEnd > carN + 2.55f)
            {
                float mid = (sStart + sEnd) * 0.5f, halfL = (sEnd - sStart) * 0.5f;
                if (!GodotGameStartWorldResolver.DoesObbHitAnyFence(fw.WallMidX + fw.Tx * alongT + fw.Nx * mid, fw.WallMidZ + fw.Tz * alongT + fw.Nz * mid, driveYaw, 1.72f, halfL, 0.15f)) break;
                sEnd -= 0.6f;
            }
        }

        internal static ArrayMesh BuildDrivewaySlabMesh(
            in ResolvedDrivewayPad pad, WorldTerrainSampler terrain, GodotWalkableSurfaceSampler sampler)
        {
            const int slices = 8;
            float halfW = pad.WidthM * 0.5f, halfL = pad.LengthM * 0.5f, rx = pad.DirZ, rz = -pad.DirX;
            var st = new SurfaceTool();
            st.Begin(Mesh.PrimitiveType.Triangles);
            Span<Vector3> topL = stackalloc Vector3[slices + 1], topR = stackalloc Vector3[slices + 1];
            Span<Vector3> botL = stackalloc Vector3[slices + 1], botR = stackalloc Vector3[slices + 1];
            for (var i = 0; i <= slices; i++)
            {
                float s = -halfL + (pad.LengthM * i) / slices;
                float cx = pad.OriginX + pad.DirX * s, cz = pad.OriginZ + pad.DirZ * s;
                float lx = cx - rx * halfW, lz = cz - rz * halfW, rrx = cx + rx * halfW, rrz = cz + rz * halfW;
                float yL = SampleDrivewaySurfaceY(terrain, sampler, lx, lz), yR = SampleDrivewaySurfaceY(terrain, sampler, rrx, rrz);
                topL[i] = new Vector3(lx, yL, lz); topR[i] = new Vector3(rrx, yR, rrz);
                botL[i] = new Vector3(lx, yL - 0.24f, lz); botR[i] = new Vector3(rrx, yR - 0.24f, rrz);
            }
            for (var i = 0; i < slices; i++)
            {
                float v0 = (pad.LengthM * i) / (slices * 2.6f), v1 = (pad.LengthM * (i + 1)) / (slices * 2.6f);
                EmitDrivewayQuad(st, topL[i], topR[i], topR[i + 1], topL[i + 1], new Vector2(0f, v0), new Vector2(1f, v0), new Vector2(1f, v1), new Vector2(0f, v1), forceUp: true);
                EmitDrivewayQuad(st, botL[i], topL[i], topL[i + 1], botL[i + 1], Vector2.Zero, Vector2.Right, Vector2.One, Vector2.Down, forceUp: false);
                EmitDrivewayQuad(st, topR[i], botR[i], botR[i + 1], topR[i + 1], Vector2.Zero, Vector2.Right, Vector2.One, Vector2.Down, forceUp: false);
            }
            EmitDrivewayQuad(st, botL[0], botR[0], topR[0], topL[0], Vector2.Zero, Vector2.Right, Vector2.One, Vector2.Down, forceUp: false);
            EmitDrivewayQuad(st, topL[slices], topR[slices], botR[slices], botL[slices], Vector2.Zero, Vector2.Right, Vector2.One, Vector2.Down, forceUp: false);
            return st.Commit();
        }

        internal static StandardMaterial3D BuildDrivewayConcreteMat()
        {
            const int s = 64;
            var img = Image.CreateEmpty(s, s, false, Image.Format.Rgb8);
            for (var y = 0; y < s; y++)
                for (var x = 0; x < s; x++)
                {
                    var seam = y <= 1 || x <= 2 || x >= s - 3;
                    var grit = (((x * 73 ^ y * 139) & 15) - 7) * 0.0045f;
                    var v = seam ? 0.44f : Math.Clamp(0.62f + grit, 0.54f, 0.70f);
                    img.SetPixel(x, y, new Color(v, v * 0.99f, v * 0.95f));
                }
            return new StandardMaterial3D
            {
                AlbedoColor = Colors.White, AlbedoTexture = ImageTexture.CreateFromImage(img),
                Roughness = 0.90f, Metallic = 0.0f, CullMode = BaseMaterial3D.CullModeEnum.Disabled
            };
        }

        private static float SampleDrivewaySurfaceY(WorldTerrainSampler terrain, GodotWalkableSurfaceSampler sampler, float x, float z)
        {
            var rawY = terrain != null ? terrain.Sample(x, z) : SampleY(terrain, sampler, x, z, 0f);
            var walkY = SampleY(terrain, sampler, x, z, rawY);
            return MathF.Max(rawY + 0.068f, MathF.Min(walkY + 0.025f, rawY + 0.16f));
        }

        private static void EmitDrivewayQuad(
            SurfaceTool st, Vector3 a, Vector3 b, Vector3 c, Vector3 d, Vector2 ua, Vector2 ub, Vector2 uc, Vector2 ud, bool forceUp)
        {
            var n = (c - a).Cross(b - a);
            n = n.LengthSquared() > 1e-6f ? n.Normalized() : Vector3.Up;
            if (forceUp && n.Y < 0f) n = -n;
            st.SetNormal(n); st.SetUV(ua); st.AddVertex(a); st.SetNormal(n); st.SetUV(ub); st.AddVertex(b); st.SetNormal(n); st.SetUV(uc); st.AddVertex(c);
            st.SetNormal(n); st.SetUV(ua); st.AddVertex(a); st.SetNormal(n); st.SetUV(uc); st.AddVertex(c); st.SetNormal(n); st.SetUV(ud); st.AddVertex(d);
        }

        private void SpawnFallbackGlbVehicle(ZomberaMain host, ResolvedOwnedVehicle v, float groundY)
        {
            var actorSys = host?.Subsystems?.ActorSystem as GodotRealActorSystem;
            if (actorSys == null) return;
            var kind = GodotPlaytestWorldRenderer.ResolveVehicleGlbKind(v.VehicleClass);
            var mesh = actorSys.GetVehicleMesh(kind, out var bottomY, out _);
            if (mesh == null) return;
            var root = new Node3D
            {
                Name = $"OwnedVehicle_{v.VehicleIndex}_{v.VehicleClass}",
                Position = new Vector3(v.X, groundY, v.Z),
                Rotation = new Vector3(0f, v.YawRad, 0f)
            };
            root.AddChild(new MeshInstance3D { Mesh = mesh, Position = new Vector3(0f, -bottomY + 0.03f, 0f) });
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
                Billboard = BaseMaterial3D.BillboardModeEnum.Enabled, FixedSize = true, PixelSize = 0.00052f,
                FontSize = 22, OutlineSize = 6, Modulate = new Color(0.98f, 0.78f, 0.36f, 1f),
                OutlineModulate = new Color(0.04f, 0.04f, 0.06f, 1f), NoDepthTest = false, Shaded = false, VisibilityRangeEnd = 10f
            });
            _visualRoot.AddChild(dog);
        }

        // W11-C2 + Red-Pen 051409: start the player INSIDE their owned-home bedroom on the elevated interior
        // floor top surface with the cutaway already active so hillside houses never sink the player below floor.
        private static void ResolveOwnedHomeInteriorSpawn(ResolvedGameStart start, ZomberaMain host)
        {
            var eb = host?.EnterableBuildings;
            var terrain = host?.WorldScene?.Terrain;
            var center = new Vector3(start.OwnedBuildingX, start.SpawnY, start.OwnedBuildingZ);
            eb?.RefreshProximity(center); // stream + activate the owned proxy so its bounds resolve
            float sx = start.OwnedBuildingX, sz = start.OwnedBuildingZ;
            var resolvedY = float.NegativeInfinity;
            if (eb != null && eb.TryResolveInteriorBedroomSpawn(start.OwnedBuildingIndex, out var pos, out _))
            { sx = pos.X; sz = pos.Z; resolvedY = pos.Y; }

            var localTerrainY = terrain != null ? terrain.Sample(sx, sz) : start.SpawnY;
            var bldgGroundOriginY = ResolveBuildingGroundOriginY(start, host, eb, terrain, localTerrainY);
            var floorY = MathF.Max(localTerrainY, bldgGroundOriginY + GodotInteriorDresser.DefaultInteriorFloorTopY);
            if (resolvedY > floorY) floorY = resolvedY;

            var spawn = new Vector3(sx, floorY, sz);
            eb?.RefreshProximity(spawn); // key the roof cutaway on the interior spawn point
            if (host?.Subsystems?.InteriorSystem is GodotInteriorDresser dresser)
            {
                dresser.ActivateCutawayForOwnedSpawnNow(start.OwnedBuildingIndex, spawn);
                if (dresser.TryGetActiveInteriorFloorY(sx, sz, out var exactFloorY) && exactFloorY > floorY)
                    floorY = exactFloorY;
            }
            start.SpawnX = sx; start.SpawnY = floorY; start.SpawnZ = sz;
        }

        private static float ResolveBuildingGroundOriginY(
            ResolvedGameStart start, ZomberaMain host, GodotEnterableBuildingSystem eb,
            WorldTerrainSampler terrain, float fallbackY)
        {
            if (eb != null && eb.TryGetResolvedBuildingBounds(start.OwnedBuildingIndex, out var kb))
                return kb.Origin.Y;
            var bldgs = host?.WorldScene?.Buildings;
            if (bldgs != null && start.OwnedBuildingIndex >= 0 && start.OwnedBuildingIndex < bldgs.Count)
            {
                var b = bldgs[start.OwnedBuildingIndex];
                return terrain != null ? MathF.Max(terrain.Sample(b.X, b.Z), b.Y) : b.Y;
            }
            return MathF.Max(start.OwnedBuildingY, fallbackY);
        }

        private static float SampleY(WorldTerrainSampler terrain, GodotWalkableSurfaceSampler sampler, float x, float z, float fallback) =>
            sampler != null ? sampler.SampleGroundY(terrain, x, z) : (terrain != null ? terrain.Sample(x, z) : fallback);
    }
}
