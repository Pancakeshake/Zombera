// GodotWildlifeAmbientVisuals.cs — Lane L5 lazy per-species Orch animal GLB loader,
// strictly upright AABB min-Y grounding (WalkableSurface + bounds lift), 140m distance culling,
// species-authentic procedural gait/pecking/hopping/crab-scuttle transforms, and 9-species verification.
// Zero per-frame heap allocations; inline .SrgbToLinear() on fallback MultiMesh colors.

using System;
using System.IO;
using Godot;

namespace Zombera.GodotSpike.Wildlife
{
    public sealed partial class GodotWildlifeAndFishingSystem
    {
        private const float CullDistanceM = 140f;
        private const float CullDistanceSq = CullDistanceM * CullDistanceM;

        private sealed class SpeciesBatch
        {
            public WildlifeSpecies Species;
            public MultiMesh Mesh;
            public MultiMeshInstance3D Node;
            public bool LoadAttempted, UsesGlb, HasGlbOnDisk;
            public float GroundLiftY, HalfWidthM = 0.28f;
            public int Count;
        }

        private ZomberaAssetPaths _paths;
        private ZomberaMain _host;
        private GodotWalkableSurfaceSampler _walkableSurface;
        private CapsuleMesh _fallbackCapsule;
        private StandardMaterial3D _fallbackMat;
        private int _discoveredOrchGlbCount;

        public int DiscoveredOrchSpeciesGlbCount => _discoveredOrchGlbCount;

        private void InitSpeciesBatches(Node3D owner, ZomberaAssetPaths paths, Aabb worldAabb)
        {
            _host = owner as ZomberaMain;
            _paths = paths;
            _walkableSurface = (_host?.Subsystems?.ActorSystem as GodotRealActorSystem)?.WalkableSurface;
            _loadedSpeciesGlbCount = 0;
            _discoveredOrchGlbCount = 0;

            _fallbackCapsule = new CapsuleMesh { Radius = 0.30f, Height = 0.95f, RadialSegments = 6, Rings = 2 };
            _fallbackMat = new StandardMaterial3D { VertexColorUseAsAlbedo = true, Roughness = 0.78f, Metallic = 0f };

            for (var i = 0; i < SpawnPlan.Length; i++)
            {
                var (species, count) = SpawnPlan[i];
                var glbId = WildlifeCatalog.GlbIdFor(species);
                var diskPath = GodotBoughtGlbLoader.ResolveGlbPath(_paths, "animals", glbId);
                var onDisk = !string.IsNullOrEmpty(diskPath) && File.Exists(diskPath);
                if (onDisk && species != WildlifeSpecies.Wolf) _discoveredOrchGlbCount++;

                var mm = new MultiMesh
                {
                    TransformFormat = MultiMesh.TransformFormatEnum.Transform3D,
                    UseColors = true,
                    InstanceCount = count,
                    VisibleInstanceCount = 0,
                    Mesh = _fallbackCapsule
                };
                RenderingServer.MultimeshSetCustomAabb(mm.GetRid(), worldAabb);
                var mmi = new MultiMeshInstance3D
                {
                    Name = $"Wildlife_{glbId}",
                    Multimesh = mm,
                    MaterialOverride = _fallbackMat,
                    CustomAabb = worldAabb,
                    ExtraCullMargin = 4096f,
                    CastShadow = GeometryInstance3D.ShadowCastingSetting.Off
                };
                _root.AddChild(mmi);
                _batches[(int)species] = new SpeciesBatch
                {
                    Species = species, Mesh = mm, Node = mmi, HasGlbOnDisk = onDisk, Count = count
                };
            }
        }

        // Lazy per-species GLB extraction on first visibility within 140m (zero startup stall!).
        private bool EnsureSpeciesGlbLoaded(SpeciesBatch batch)
        {
            if (batch == null) return false;
            if (batch.LoadAttempted) return batch.UsesGlb;
            batch.LoadAttempted = true;

            var glbId = WildlifeCatalog.GlbIdFor(batch.Species);
            var heightM = WildlifeCatalog.TargetHeightM(batch.Species);
            if (!GodotBoughtGlbLoader.TryGetNormalizedMesh(_paths, "animals", glbId, heightM, out var glbMesh))
                return false;

            var aabb = glbMesh.GetAabb();
            batch.GroundLiftY = MathF.Max(0f, -aabb.Position.Y);
            batch.HalfWidthM = Math.Clamp(aabb.Size.X * 0.5f, 0.08f, 0.58f);
            batch.UsesGlb = true;
            batch.Mesh.InstanceCount = 0;
            batch.Mesh.UseColors = false;
            batch.Mesh.Mesh = glbMesh;
            batch.Mesh.InstanceCount = batch.Count;
            batch.Mesh.VisibleInstanceCount = 0;
            batch.Node.MaterialOverride = null;
            _loadedSpeciesGlbCount++;
            GodotBoughtGlbLoader.RecordBatchInstances(batch.Count);
            return true;
        }

        private float SampleWalkableGroundY(float x, float z)
        {
            if (_walkableSurface == null && _host?.Subsystems?.ActorSystem is GodotRealActorSystem actors)
                _walkableSurface = actors.WalkableSurface;
            return _walkableSurface != null
                ? _walkableSurface.SampleWalkableGroundY(_terrain, x, z)
                : (_terrain?.Sample(x, z) ?? 0f);
        }

        // Distance-cull beyond 140m and compact visible agents into contiguous MultiMesh slots (zero draw calls when empty).
        private void FlushVisibleSpeciesBatches(Vector2 focus)
        {
            for (var s = 0; s < _batches.Length; s++)
            {
                var batch = _batches[s];
                if (batch?.Mesh == null) continue;
                var vis = 0;
                for (var i = 0; i < _agents.Count; i++)
                {
                    var a = _agents[i];
                    if ((int)a.Def.Species != s || !a.Visible) continue;
                    float dx = a.Pos.X - focus.X, dz = a.Pos.Z - focus.Y;
                    if (dx * dx + dz * dz > CullDistanceSq) continue;
                    if (vis == 0 && !batch.LoadAttempted) EnsureSpeciesGlbLoaded(batch);
                    if (vis >= batch.Count) break;
                    batch.Mesh.SetInstanceTransform(vis, BuildAgentTransform(a, batch));
                    if (!batch.UsesGlb) batch.Mesh.SetInstanceColor(vis, a.Def.Tint.SrgbToLinear());
                    vis++;
                }
                batch.Mesh.VisibleInstanceCount = vis;
            }
        }

        private static Transform3D BuildAgentTransform(WildAgent a, SpeciesBatch batch)
        {
            var baseY = a.Pos.Y + (batch.UsesGlb ? batch.GroundLiftY : 0.48f);
            if (a.Dead)
            {
                var sideRot = new Basis(Vector3.Up, a.VisualYaw) * new Basis(Vector3.Back, MathF.PI * 0.5f);
                return new Transform3D(sideRot, new Vector3(a.Pos.X, baseY + batch.HalfWidthM * 0.65f, a.Pos.Z));
            }

            var species = a.Def.Species;
            var yaw = species == WildlifeSpecies.Crab ? a.VisualYaw + MathF.PI * 0.5f : a.VisualYaw;
            var lungeAlpha = a.LungeTimer > 0f ? MathF.Sin((a.LungeTimer / 0.45f) * MathF.PI) : 0f;
            ComputeProceduralGait(a, species, lungeAlpha, out var pitch, out var roll, out var bobY);

            var basis = new Basis(Vector3.Up, yaw) * new Basis(Vector3.Right, pitch) * new Basis(Vector3.Back, roll);
            var lungeFwd = lungeAlpha * 0.35f;
            var pos = new Vector3(
                a.Pos.X + MathF.Sin(a.VisualYaw) * lungeFwd,
                baseY + bobY + lungeAlpha * 0.06f,
                a.Pos.Z + MathF.Cos(a.VisualYaw) * lungeFwd);
            return new Transform3D(basis, pos);
        }

        private static void ComputeProceduralGait(
            WildAgent a, WildlifeSpecies species, float lungeAlpha,
            out float pitch, out float roll, out float bobY)
        {
            var moving = a.State is WildState.Roam or WildState.Flee or WildState.Aggro;
            var strideSin = MathF.Sin(a.StridePhase);
            var strideAbs = MathF.Abs(strideSin);

            pitch = -lungeAlpha * 0.22f;
            roll = moving ? strideSin * (species is WildlifeSpecies.Bear or WildlifeSpecies.Pig or WildlifeSpecies.Chicken ? 0.065f : 0.032f) : 0f;
            bobY = moving ? strideAbs * 0.032f : 0f;

            if (a.State == WildState.Alert) { pitch = -0.16f + 0.03f * MathF.Sin(a.IdlePhase * 2.1f); return; }
            if (species == WildlifeSpecies.WildRabbit && moving)
            { bobY = strideAbs * 0.20f; pitch += MathF.Cos(a.StridePhase) * 0.14f; return; }
            if (species == WildlifeSpecies.Crab)
            { bobY = moving ? strideAbs * 0.015f : 0f; roll = moving ? strideSin * 0.045f : 0f; return; }
            if (a.State != WildState.Graze) return;

            pitch = species switch
            {
                WildlifeSpecies.Chicken => MathF.Max(0f, MathF.Sin(a.IdlePhase * 2.4f)) * 0.34f,
                WildlifeSpecies.WildBoar or WildlifeSpecies.Pig => 0.20f + 0.10f * MathF.Sin(a.IdlePhase * 1.6f),
                WildlifeSpecies.WildRabbit => 0.04f,
                _ => 0.16f + 0.10f * MathF.Sin(a.IdlePhase)
            };
        }

        private bool VerifyAllNineOrchSpeciesGlbs(out int discovered, out int loaded, out bool groundingOk)
        {
            discovered = 0; loaded = 0; groundingOk = true;
            var allNine = WildlifeCatalog.OrchNineSpecies;
            for (var i = 0; i < allNine.Length; i++)
            {
                var sp = allNine[i];
                var batch = _batches[(int)sp];
                if (batch == null) { groundingOk = false; continue; }
                if (batch.HasGlbOnDisk) discovered++;
                if (!EnsureSpeciesGlbLoaded(batch)) continue;
                loaded++;
                var aabb = batch.Mesh.Mesh.GetAabb();
                var groundedMinY = aabb.Position.Y + batch.GroundLiftY;
                if (aabb.Size.Y < 0.04f || groundedMinY < -0.02f) groundingOk = false;
            }
            return discovered == allNine.Length && loaded == allNine.Length && groundingOk;
        }
    }
}
