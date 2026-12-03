// Streams authored grass into the terrain's pinned cells. Each species shares four mesh batches.
using System;
using System.Collections.Generic;
using Godot;

namespace Zombera.GodotSpike
{
    public sealed partial class GodotTerrainGrassSystem
    {
        private const float WaysideNearRadius = 5.5f;
        private const float WaysideOuterRadius = 24f;
        private const float UnderstoryStart = 15f;
        private const float UnderstoryEnd = WaysideOuterRadius - ShiftThresholdM;
        private const float UnderstoryCullRadius = UnderstoryStart - ShiftThresholdM;
        private const int NearBudget = 160;
        private const int FarBudget = 960;
        private const int StatesPerSpecies = 4;
        private static readonly string[] Species = { "meadow_fescue", "blue_verge", "tawny_brome" };
        private static readonly string[] Variants = { "", "_lod1", "_cut", "_cut_lod1" };

        private readonly MultiMeshInstance3D[] _batches = new MultiMeshInstance3D[12];
        private readonly MultiMesh[] _batchMeshes = new MultiMesh[12];
        private readonly long[][] _batchKeys = new long[12][];
        private readonly int[] _batchCounts = new int[12];
        private readonly Aabb[] _standingBounds = new Aabb[3];
        private readonly Dictionary<long, WaysideTuft> _visibleTufts = new(FarBudget + NearBudget);
        private readonly HashSet<long> _cutCells = new();
        private int _nearCount, _farCount;

        private readonly record struct WaysideTuft(Transform3D Transform, int Batch, int Index);

        private void InitializeWaysideBatches()
        {
            var parent = new Node3D { Name = "Wayside" };
            _root.AddChild(parent);
            for (var species = 0; species < Species.Length; species++)
            {
                for (var variant = 0; variant < StatesPerSpecies; variant++)
                    CreateWaysideBatch(parent, species, variant);
            }
        }

        private void CreateWaysideBatch(Node3D parent, int species, int variant)
        {
            var name = Species[species] + Variants[variant];
            var mesh = GD.Load<ArrayMesh>($"res://assets/cuttable_grass/{name}.res");
            var capacity = (variant & 1) == 0 ? NearBudget : FarBudget;
            var batch = species * StatesPerSpecies + variant;
            var mm = new MultiMesh
            {
                TransformFormat = MultiMesh.TransformFormatEnum.Transform3D, Mesh = mesh,
                InstanceCount = capacity, VisibleInstanceCount = 0
            };
            var node = new MultiMeshInstance3D
            {
                Name = name, Multimesh = mm, MaterialOverride = _waysideMat,
                CastShadow = GeometryInstance3D.ShadowCastingSetting.Off
            };
            parent.AddChild(node);
            node.SetInstanceShaderParameter("blend_to_meadow", true);
            _batches[batch] = node;
            _batchMeshes[batch] = mm;
            _batchKeys[batch] = new long[capacity];
            if (variant == 0) _standingBounds[species] = mesh.GetAabb();
        }

        private void BeginWaysideBatches()
        {
            Array.Clear(_batchCounts);
            _visibleTufts.Clear();
            _nearCount = 0;
            _farCount = 0;
        }

        private void PlaceWaysideCell(long key, float distanceSquared, Transform3D transform, int species, bool cut)
        {
            if (distanceSquared > WaysideOuterRadius * WaysideOuterRadius || species < 0) return;

            var near = distanceSquared < WaysideNearRadius * WaysideNearRadius;
            if (near ? _nearCount >= NearBudget : _farCount >= FarBudget) return;
            var batch = species * StatesPerSpecies + (near ? 0 : 1) + (cut ? 2 : 0);
            AddWaysideInstance(key, transform, batch);
            if (near) _nearCount++;
            else _farCount++;
        }

        private static int WaysideSpecies(int cx, int cz, Vector3 point, bool yard)
        {
            var exposure = 0.5f + 0.5f * MathF.Sin(point.X * 0.071f + point.Z * 0.045f);
            var mix = HashCell(cx, cz, 479u);
            if (mix < (yard ? 0.53f : 0.32f)) return 0;
            return mix < 0.8f - 0.20f * exposure ? 1 : 2;
        }

        private void AddWaysideInstance(long key, Transform3D transform, int batch)
        {
            var index = _batchCounts[batch]++;
            _batchMeshes[batch].SetInstanceTransform(index, transform);
            _batchKeys[batch][index] = key;
            _visibleTufts[key] = new WaysideTuft(transform, batch, index);
        }

        private void FinishWaysideBatches(Vector2 focus)
        {
            var y = _scene.Terrain.Sample(focus.X, focus.Y);
            var bounds = new Aabb(new Vector3(focus.X - 26f, y - 120f, focus.Y - 26f), new Vector3(52f, 240f, 52f));
            for (var i = 0; i < _batches.Length; i++)
            {
                _batches[i].CustomAabb = bounds;
                _batchMeshes[i].VisibleInstanceCount = _batchCounts[i];
            }
        }

        private int WaysideFingerprint()
        {
            var hash = new HashCode();
            foreach (var (cell, tuft) in _visibleTufts)
            {
                hash.Add(cell);
                hash.Add(tuft);
            }
            return hash.ToHashCode();
        }

        private bool CheckWaysideBatches()
        {
            if (_nearCount + _farCount != _visibleTufts.Count || _visibleTufts.Count == 0) return false;
            if (_nearCount > NearBudget || _farCount > FarBudget) return false;
            var shared = _batches[0].Multimesh.Mesh.SurfaceGetMaterial(0);
            if (shared == null || _waysideMat == null || _waysideMat == shared) return false;
            for (var i = 0; i < _batches.Length; i++)
            {
                var mm = _batches[i].Multimesh;
                if (_batches[i].MaterialOverride != _waysideMat) return false;
                if (mm.VisibleInstanceCount != _batchCounts[i] || mm.Mesh.SurfaceGetMaterial(0) != shared) return false;
            }
            foreach (var (cell, tuft) in _visibleTufts)
            {
                var p = tuft.Transform.Origin;
                if (!TryEvaluateGrassPlacement(_scene.Terrain, p.X, p.Z, out var ground, out _)) return false;
                if (Mathf.Abs(ground - p.Y) > 0.01f || _cutCells.Contains(cell) != ((tuft.Batch & 2) != 0)) return false;
            }
            return true;
        }
    }
}
