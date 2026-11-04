// Unit completion = one commit. Reads current + baseline, builds the layer slice,
// writes every owning tile (so shared edges stay identical), records the delta,
// deposits yield, reports vandalism and grants XP.
using System;
using System.Buffers;

namespace Zombera.Landscaping
{
    public sealed partial class LandscapeWorkHandler
    {
        private void CommitUnit(Claim claim, in ToolInfo tool, float nowGameHour)
        {
            int unitIndex = claim.Unit;
            WorkUnit unit = _job.Plan.GetUnit(unitIndex);
            int originX = _job.Plan.OriginX;
            int originZ = _job.Plan.OriginZ;
            int width = _job.Plan.Width;
            int height = _job.Plan.Height;
            int count = width * height;
            var current = new float[count];
            if (!LandscapeSurfaceIO.TryRead(_context.Surfaces, originX, originZ, width, height, current))
            {
                claim.ProgressGameMinutes = 0f;
                return;
            }

            var baseline = new float[count];
            BuildBaseline(originX, originZ, width, height, current, baseline);
            var proposed = new float[count];
            _job.Plan.FillUnitDelta(unitIndex, proposed);
            ApplyPrecisionOffset(unit, claim.WorkerId, originX, originZ, width, proposed);

            var active = new float[count];
            for (int i = 0; i < count; i++)
            {
                active[i] = proposed[i] != 0f ? 1f : 0f;
            }

            var mask = new ProtectionMask(originX, originZ, width, height);
            var patch = new HeightPatch(originX, originZ, width, height, current);
            StampProtection(mask, patch);
            var committed = new float[count];
            ConstraintPipeline.Apply(new HeightPatch(originX, originZ, width, height, baseline), patch,
                                     proposed, active, mask, _job.Limits.ToConstraintLimits(), committed,
                                     out _);
            if (!FindCommittedBounds(committed, width, height, out int minX, out int minZ, out int maxX,
                                     out int maxZ))
            {
                FinishUnit(claim);
                return;
            }

            VolumeResult volume = VolumeMeter.Measure(committed);
            WriteCommitted(originX, originZ, width, height, minX, minZ, maxX, maxZ, current, committed);
            _job.CommittedCutM3 += volume.CutM3;
            _job.CommittedFillM3 += volume.FillM3;
            DepositYield(unit, volume);
            ReportForeignLand(claim.WorkerId, unit);
            GrantXp(claim.WorkerId, unit, volume.MovedM3, nowGameHour);
            FinishUnit(claim);
        }

        private void BuildBaseline(int originX, int originZ, int width, int height, float[] current,
                                   float[] baseline)
        {
            for (int z = 0; z < height; z++)
            {
                for (int x = 0; x < width; x++)
                {
                    int index = z * width + x;
                    float delta = 0f;
                    if (_context.Registry != null)
                    {
                        int worldX = originX + x;
                        int worldZ = originZ + z;
                        WorldSampleGrid.WorldToTile(worldX, out int tileX, out int localX);
                        WorldSampleGrid.WorldToTile(worldZ, out int tileZ, out int localZ);
                        TileDeltaStore store = _context.Registry.GetStore(tileX, tileZ);
                        if (store != null)
                        {
                            delta = store.GetDelta(localX, localZ);
                        }
                    }

                    baseline[index] = current[index] - delta;
                }
            }
        }

        private void ApplyPrecisionOffset(WorkUnit unit, long workerId, int originX, int originZ, int width,
                                          float[] proposed)
        {
            if (_job.Op != LandscapeOp.Flatten)
            {
                return;
            }

            float eased = _context.Skill != null ? _context.Skill.Eased01(workerId) : _job.Limits.Eased01;
            float offset = LandscapingSkill.PrecisionOffset(_job.JobId, unit.CellKey, eased);
            for (int z = 0; z < proposed.Length / width; z++)
            {
                for (int x = 0; x < width; x++)
                {
                    int index = z * width + x;
                    float slice = proposed[index];
                    float target = _job.TargetDelta[index];
                    if (slice == 0f || Math.Abs(target) < 1e-6f)
                    {
                        continue;
                    }

                    float weight = _job.Brush.Weight(
                        WorldSampleGrid.MetresFromSample(originX + x),
                        WorldSampleGrid.MetresFromSample(originZ + z));
                    float fraction = Math.Abs(slice) / Math.Abs(target);
                    proposed[index] = slice + offset * weight * fraction;
                }
            }
        }

        private void StampProtection(ProtectionMask mask, HeightPatch patch)
        {
            if (_context.Protection == null)
            {
                return;
            }

            for (int i = 0; i < _context.Protection.Length; i++)
            {
                _context.Protection[i]?.Stamp(mask, patch);
            }
        }

        private static bool FindCommittedBounds(float[] committed, int width, int height, out int minX,
                                                out int minZ, out int maxX, out int maxZ)
        {
            minX = width;
            minZ = height;
            maxX = -1;
            maxZ = -1;
            for (int z = 0; z < height; z++)
            {
                for (int x = 0; x < width; x++)
                {
                    if (committed[z * width + x] == 0f)
                    {
                        continue;
                    }

                    if (x < minX) minX = x;
                    if (x > maxX) maxX = x;
                    if (z < minZ) minZ = z;
                    if (z > maxZ) maxZ = z;
                }
            }

            return maxX >= minX && maxZ >= minZ;
        }

        private void WriteCommitted(int originX, int originZ, int width, int height, int minX, int minZ,
                                    int maxX, int maxZ, float[] current, float[] committed)
        {
            int boxWidth = maxX - minX + 1;
            int boxHeight = maxZ - minZ + 1;
            TileSpan span = WorldSampleGrid.GetTileSpan(originX + minX, originZ + minZ, boxWidth, boxHeight);
            bool paint = _job.Op != LandscapeOp.Smooth;
            for (int i = 0; i < span.Count; i++)
            {
                TileLocalRect rect = span[i];
                if (!_context.Surfaces.TryGet(rect.TileX, rect.TileZ, out ITerrainTileSurface surface) ||
                    surface == null)
                {
                    continue;
                }

                WriteTileRect(rect, originX, originZ, width, current, committed, paint);
            }
        }

        private void WriteTileRect(TileLocalRect rect, int originX, int originZ, int planWidth,
                                   float[] current, float[] committed, bool paint)
        {
            int count = rect.Width * rect.Height;
            float[] absolute = ArrayPool<float>.Shared.Rent(count);
            float[] delta = ArrayPool<float>.Shared.Rent(count);
            try
            {
                float oldMin = float.MaxValue;
                float oldMax = float.MinValue;
                float newMin = float.MaxValue;
                float newMax = float.MinValue;
                for (int z = 0; z < rect.Height; z++)
                {
                    int patchZ = rect.TileZ * LandscapeConstants.CellsPerTileEdge + rect.LocalZ + z - originZ;
                    for (int x = 0; x < rect.Width; x++)
                    {
                        int patchX = rect.TileX * LandscapeConstants.CellsPerTileEdge + rect.LocalX + x - originX;
                        int source = patchZ * planWidth + patchX;
                        int target = z * rect.Width + x;
                        float before = current[source];
                        float after = before + committed[source];
                        absolute[target] = after;
                        delta[target] = committed[source];
                        if (before < oldMin) oldMin = before;
                        if (before > oldMax) oldMax = before;
                        if (after < newMin) newMin = after;
                        if (after > newMax) newMax = after;
                    }
                }

                _context.Queue.Enqueue(new TileCommit
                {
                    TileX = rect.TileX,
                    TileZ = rect.TileZ,
                    LocalX = rect.LocalX,
                    LocalZ = rect.LocalZ,
                    Width = rect.Width,
                    Height = rect.Height,
                    PaintDirt = paint,
                    HeightsMetres = absolute,
                });
                _context.Registry?.RecordCommit(rect.TileX, rect.TileZ, rect.LocalX, rect.LocalZ, rect.Width,
                                                rect.Height, delta);
                TrackTile(ref _passTouch, ref _passTouchCount, rect, oldMin, oldMax, newMin, newMax);
                TrackTile(ref _jobTouch, ref _jobTouchCount, rect, oldMin, oldMax, newMin, newMax);
            }
            finally
            {
                // Enqueue copies HeightsMetres and RecordCommit reads delta synchronously, so both pooled
                // buffers are free to return before the commit is pumped.
                ArrayPool<float>.Shared.Return(absolute);
                ArrayPool<float>.Shared.Return(delta);
            }
        }

        private static void TrackTile(ref TileTouch[] touches, ref int count, TileLocalRect rect,
                                      float oldMin, float oldMax, float newMin, float newMax)
        {
            float minX = WorldSampleGrid.MetresFromSample(rect.TileX * LandscapeConstants.CellsPerTileEdge +
                                                          rect.LocalX);
            float minZ = WorldSampleGrid.MetresFromSample(rect.TileZ * LandscapeConstants.CellsPerTileEdge +
                                                          rect.LocalZ);
            float maxX = WorldSampleGrid.MetresFromSample(rect.TileX * LandscapeConstants.CellsPerTileEdge +
                                                          rect.LocalX + rect.Width);
            float maxZ = WorldSampleGrid.MetresFromSample(rect.TileZ * LandscapeConstants.CellsPerTileEdge +
                                                          rect.LocalZ + rect.Height);
            for (int i = 0; i < count; i++)
            {
                if (touches[i].TileX != rect.TileX || touches[i].TileZ != rect.TileZ)
                {
                    continue;
                }

                touches[i].MinX = Math.Min(touches[i].MinX, minX);
                touches[i].MinZ = Math.Min(touches[i].MinZ, minZ);
                touches[i].MaxX = Math.Max(touches[i].MaxX, maxX);
                touches[i].MaxZ = Math.Max(touches[i].MaxZ, maxZ);
                touches[i].MinOldY = Math.Min(touches[i].MinOldY, oldMin);
                touches[i].MaxOldY = Math.Max(touches[i].MaxOldY, oldMax);
                touches[i].MinNewY = Math.Min(touches[i].MinNewY, newMin);
                touches[i].MaxNewY = Math.Max(touches[i].MaxNewY, newMax);
                return;
            }

            if (count == touches.Length)
            {
                Array.Resize(ref touches, touches.Length * 2);
            }

            touches[count] = new TileTouch
            {
                Used = true,
                TileX = rect.TileX,
                TileZ = rect.TileZ,
                MinX = minX,
                MinZ = minZ,
                MaxX = maxX,
                MaxZ = maxZ,
                MinOldY = oldMin,
                MaxOldY = oldMax,
                MinNewY = newMin,
                MaxNewY = newMax,
            };
            count++;
        }

        private void DepositYield(WorkUnit unit, in VolumeResult volume)
        {
            if (volume.CutM3 <= 0f)
            {
                return;
            }

            int beforeDirt = _job.Yield.DirtUnits;
            int beforeStone = _job.Yield.StoneUnits;
            int beforeClay = _job.Yield.ClayUnits;
            _job.Yield.Add(volume.CutM3, _job.Family, 0f, _job.DistanceToWater);
            Deposit(MaterialKind.Dirt, _job.Yield.DirtUnits - beforeDirt, unit.WorldX, unit.WorldZ);
            Deposit(MaterialKind.Stone, _job.Yield.StoneUnits - beforeStone, unit.WorldX, unit.WorldZ);
            Deposit(MaterialKind.Clay, _job.Yield.ClayUnits - beforeClay, unit.WorldX, unit.WorldZ);
        }

        private void Deposit(MaterialKind kind, int units, float siteX, float siteZ)
        {
            if (units <= 0)
            {
                return;
            }

            int deposited = _context.Material != null
                ? _context.Material.Deposit(siteX, siteZ, kind, units)
                : 0;
            int spill = units - deposited;
            if (spill <= 0)
            {
                return;
            }

            _job.SpoilUnits += spill;
            if (_job.SpoilUnits > SpoilCap)
            {
                _job.SpoilUnits = SpoilCap;
            }
        }

        private void ReportForeignLand(long workerId, WorkUnit unit)
        {
            if (_context.Witness == null || _context.ForeignLand == null)
            {
                return;
            }

            if (!_context.ForeignLand.TryGetForeignOwner(unit.WorldX, unit.WorldZ, out long ownerKey))
            {
                return;
            }

            float y = LandscapeSurfaceIO.TrySampleHeight(_context.Surfaces, unit.WorldX, unit.WorldZ,
                                                         out float height)
                ? height
                : 0f;
            _context.Witness.ReportVandalism(workerId, unit.WorldX, y, unit.WorldZ, ownerKey);
        }

        private void GrantXp(long workerId, WorkUnit unit, float movedM3, float nowGameHour)
        {
            LandscapeXpLedger ledger = _context.XpLedger ?? _fallbackLedger;
            float xp = ledger.Grant(unit.CellKey, _job.JobId, movedM3, nowGameHour);
            if (xp <= 0f)
            {
                return;
            }

            _context.XpSink?.Grant(workerId, xp);
            _job.AddXp(workerId, xp);
        }

        private void FinishUnit(Claim claim)
        {
            int unit = claim.Unit;
            if (unit >= 0 && unit < _unitOwner.Length)
            {
                _unitOwner[unit] = -1;
                _unitDirtPaid[unit] = false;
                _job.Plan.MarkDone(unit);
            }

            claim.Unit = -1;
            claim.ProgressGameMinutes = 0f;
        }

        private void EmitPassRebake()
        {
            for (int i = 0; i < _passTouchCount; i++)
            {
                EmitRebake(_passTouch[i]);
            }
        }

        private void EmitFinalRebake()
        {
            for (int i = 0; i < _jobTouchCount; i++)
            {
                EmitRebake(_jobTouch[i]);
            }
        }

        private void EmitRebake(in TileTouch touch)
        {
            if (!touch.Used || _context.Nav == null)
            {
                return;
            }

            _context.Nav.RequestRegionRebake(new WorldAabb(
                touch.MinX - 2f,
                Math.Min(touch.MinOldY, touch.MinNewY) - 1f,
                touch.MinZ - 2f,
                touch.MaxX + 2f,
                Math.Max(touch.MaxOldY, touch.MaxNewY) + 1f,
                touch.MaxZ + 2f));
        }
    }
}
