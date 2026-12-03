// Reuses placement in overlapping rings and submits the distant blade transforms and colors together.
using System;
using Godot;

namespace Zombera.GodotSpike
{
    public sealed partial class GodotTerrainGrassSystem
    {
        // Either active ring is at most 72 cells across. Wrapping both axes bounds memory during long trips.
        private const int PlacementSide = 128;
        private const int RingStride = 16;
        private readonly Placement[] _heroPlacements = new Placement[PlacementSide * PlacementSide];
        private readonly Placement[] _meadowPlacements = new Placement[PlacementSide * PlacementSide];
        private readonly float[] _heroBuffer = new float[MaxHeroInstances * RingStride];
        private readonly float[] _meadowBuffer = new float[MaxMeadowInstances * RingStride];
        private int _placementRevision = 1;

        private struct Placement
        {
            public long Key;
            public int Revision, Species;
            public bool Eligible;
            public Transform3D Transform;
            public Color Color;
        }

        private ref Placement CachedPlacement(int cx, int cz, Vector2 sample, bool hero)
        {
            var key = PackCell(cx, cz);
            var slots = hero ? _heroPlacements : _meadowPlacements;
            var index = (cz & (PlacementSide - 1)) * PlacementSide + (cx & (PlacementSide - 1));
            ref var slot = ref slots[index];
            if (slot.Revision != _placementRevision || slot.Key != key)
            {
                slot = EvaluateCell(cx, cz, sample, hero);
                slot.Key = key;
                slot.Revision = _placementRevision;
            }
            return ref slot;
        }

        private Placement EvaluateCell(int cx, int cz, Vector2 sample, bool hero)
        {
            var density = HashCell(cx, cz, 211u);
            var clump = 0.5f + 0.5f * MathF.Sin(sample.X * 0.085f + MathF.Cos(sample.Y * 0.092f));
            if (density > 0.72f + clump * 0.28f) return default;
            if (!TryEvaluateGrassPlacement(_scene.Terrain, sample.X, sample.Y, out var y, out var slope, out var up, MaxTerrainHeightM, out var beach)) return default;
            if (beach.Influence > 0f && HashCell(cx, cz, 863u) > beach.Cover) return default;

            var point = new Vector3(sample.X, y, sample.Y);
            var yard = !_clearance.IsClearOfBuildings(point.X, point.Z, 9.5f);
            var species = -1;
            if (hero)
            {
                var cover = 0.46f + 0.20f * MathF.Sin(point.X * 0.31f + MathF.Sin(point.Z * 0.22f));
                if (HashCell(cx, cz, 607u) < beach.Influence)
                    species = HashCell(cx, cz, 479u) < 0.24f ? 0 : 2;
                else if (HashCell(cx, cz, 569u) <= cover) species = WaysideSpecies(cx, cz, point, yard);
            }
            var transform = BuildTuftTransform(point, up, yard, slope, density, HashCell(cx, cz, 307u));
            var color = ComputeBiomeGrassColor(point.X, point.Z, point.Y, yard, density);
            if (beach.Influence > 0f)
            {
                float width = 1f + beach.Influence * (0.13f + 0.21f*density);
                transform.Basis = transform.Basis.ScaledLocal(new Vector3(width, 1f + 0.45f*beach.Influence, width));
                color = color.Lerp(DuneSage.Lerp(DuneStraw, density), beach.Influence * 0.86f);
            }
            return new Placement
            {
                Eligible = true, Species = species,
                Transform = transform,
                Color = color.SrgbToLinear()
            };
        }

        private void SetGroundSurface(ZomberaMain host)
        {
            if (_groundSurface != null) _groundSurface.TerrainTileIndexed -= InvalidateRenderedTile;
            if (_terrainTiles != null) _terrainTiles.GroundChanged -= OnGroundChanged;
            _terrainTiles = host?.GetNodeOrNull<GodotTerrainContactMap>("TerrainAndWater");
            _groundSurface = null;
            if (_terrainTiles != null) _terrainTiles.GroundChanged += OnGroundChanged;
            else if (host?.Subsystems?.ActorSystem is GodotRealActorSystem actors && actors.WalkableSurface != null)
            {
                _groundSurface = actors.WalkableSurface;
                _groundSurface.TerrainTileIndexed += InvalidateRenderedTile;
            }
        }

        private void OnGroundChanged(Rect2? area)
        {
            if (area is Rect2 tile) InvalidateRenderedTile(tile);
            else
            {
                _placementRevision++;
                _groundChanged = true;
            }
        }

        private void InvalidateRenderedTile(Rect2 tile)
        {
            if (float.IsNaN(_lastGuardCenter.X)) return;
            // Include the four one-metre slope probes and all cells retained since the last guard build.
            var bounds = tile.Grow(1f);
            if (!bounds.Grow(GuardRebuildDistM + MeadowOuterM).HasPoint(_lastGuardCenter)) return;
            InvalidateTileCells(_heroPlacements, HeroStepM, bounds);
            InvalidateTileCells(_meadowPlacements, MeadowStepM, bounds);
            if (bounds.Grow(MeadowOuterM).HasPoint(_lastRingCenter) ||
                (_authoredPatch != null && bounds.Grow(2f).HasPoint(_patchCenter))) _groundChanged = true;
        }

        private void InvalidateTileCells(Placement[] slots, float step, Rect2 tile)
        {
            var minX = Mathf.FloorToInt(tile.Position.X / step);
            var minZ = Mathf.FloorToInt(tile.Position.Y / step);
            var maxX = Mathf.FloorToInt(tile.End.X / step);
            var maxZ = Mathf.FloorToInt(tile.End.Y / step);
            foreach (ref var slot in slots.AsSpan())
            {
                if (slot.Revision != _placementRevision) continue;
                var x = (int)(slot.Key >> 32);
                var z = unchecked((int)slot.Key);
                if (x >= minX && x <= maxX && z >= minZ && z <= maxZ) slot.Revision = 0;
            }
        }

        private static void WriteRingInstance(float[] buffer, int index, in Placement cell)
        {
            var start = index * RingStride;
            var basis = cell.Transform.Basis;
            var pos = cell.Transform.Origin;
            WriteRow(buffer, start, basis.Row0, pos.X);
            WriteRow(buffer, start + 4, basis.Row1, pos.Y);
            WriteRow(buffer, start + 8, basis.Row2, pos.Z);
            buffer[start + 12] = cell.Color.R;
            buffer[start + 13] = cell.Color.G;
            buffer[start + 14] = cell.Color.B;
            buffer[start + 15] = cell.Color.A;
        }

        private static void WriteRow(float[] buffer, int offset, Vector3 row, float origin)
        {
            buffer[offset] = row.X;
            buffer[offset + 1] = row.Y;
            buffer[offset + 2] = row.Z;
            buffer[offset + 3] = origin;
        }
    }
}
