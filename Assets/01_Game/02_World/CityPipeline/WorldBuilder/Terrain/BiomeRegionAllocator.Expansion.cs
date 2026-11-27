namespace Zombera.World.CityPipeline.WorldBuilder
{
    public static partial class BiomeRegionAllocator
    {
        private sealed partial class RegionGrowth
        {
            // ------------------------------------------------------------ quota growth

            /// <summary>
            /// Guarantees every seeded biome its authored minimum: regions take turns claiming their
            /// best frontier cell so no biome can be boxed out before it reaches its floor.
            /// </summary>
            private void GrowToFloors()
            {
                while (true)
                {
                    var progressed = false;
                    for (var r = 0; r < _regions.Count; r++)
                        progressed |= GrowRegionTowardsFloor(_regions[r]);

                    if (!progressed)
                        return;
                }
            }

            private bool GrowRegionTowardsFloor(Region region)
            {
                var slot = region.Slot;
                var floor = _floors[slot];
                if (_assigned[slot] >= floor)
                    return false;

                var progressed = false;
                var take = floor / 200;
                if (take < 1)
                    take = 1;

                for (var n = 0; n < take && _assigned[slot] < floor; n++)
                {
                    if (!PopBestFrontier(region, out var cell))
                        break;
                    Assign(region, cell);
                    progressed = true;
                }

                return progressed;
            }

            /// <summary>
            /// Competitive expansion up to the sampled quota: every active region exposes its most
            /// suitable frontier cell and the global best one is claimed.
            /// </summary>
            private void GrowToTargets()
            {
                while (true)
                {
                    var region = PickRegionWithBestFrontier();
                    if (region == null)
                        return;
                    if (!PopBestFrontier(region, out var cell))
                    {
                        region.Exhausted = true;
                        continue;
                    }

                    Assign(region, cell);
                }
            }

            private Region PickRegionWithBestFrontier()
            {
                Region best = null;
                var bestScore = 0f;
                var bestCell = -1;

                for (var r = 0; r < _regions.Count; r++)
                {
                    var region = _regions[r];
                    if (region.Exhausted || _assigned[region.Slot] >= _targets[region.Slot])
                        continue;
                    if (!region.Heap.TryPeek(out var cell, out var score))
                        continue;
                    if (best != null && !IsBetterCandidate(score, cell, bestScore, bestCell))
                        continue;

                    best = region;
                    bestScore = score;
                    bestCell = cell;
                }

                return best;
            }

            // ------------------------------------------------------------ island back-fill

            /// <summary>
            /// Whatever land the seeded regions did not claim — minor disconnected islands and the
            /// pockets growing regions sealed off — is filled afterwards by suitability: the
            /// best-fitting biome that still owes quota takes the first unowned cell and grows from
            /// there. Components are visited largest-first and cells in index order, so the result
            /// stays deterministic, and the scan is a single pass over the land rather than a
            /// per-pocket sweep of the whole landmass.
            /// </summary>
            private void FillRemainingComponents()
            {
                for (var component = 0; component < _componentTotal; component++)
                    FillComponent(component);
            }

            private void FillComponent(int component)
            {
                var start = _componentStart[component];
                var end = start + _componentCount[component];
                for (var i = start; i < end; i++)
                {
                    var cell = _componentCells[i];
                    if (_assignment[cell] != -1)
                        continue;

                    var slot = PickSlotWithQuotaForCell(cell);
                    if (slot < 0)
                        return;

                    var region = new Region { Slot = slot };
                    _regions.Add(region);
                    Assign(region, cell);
                    GrowRegionToQuota(region);
                }
            }

            private void GrowRegionToQuota(Region region)
            {
                while (_assigned[region.Slot] < _targets[region.Slot])
                {
                    if (!PopBestFrontier(region, out var cell))
                        return;
                    Assign(region, cell);
                }
            }

            /// <summary>Best-fitting biome for a cell among the slots that still owe quota.</summary>
            private int PickSlotWithQuotaForCell(int cell)
            {
                var bestSlot = -1;
                var bestScore = 0f;
                var bestRemaining = 0;

                for (var slot = 0; slot < _biomes.Count; slot++)
                {
                    var remaining = _targets[slot] - _assigned[slot];
                    if (remaining <= 0)
                        continue;

                    var score = Suitability(cell, slot);
                    if (bestSlot >= 0 &&
                        !IsBetterFillCandidate(score, remaining, slot, bestScore, bestRemaining, bestSlot))
                        continue;

                    bestSlot = slot;
                    bestScore = score;
                    bestRemaining = remaining;
                }

                return bestSlot;
            }

            private static bool IsBetterFillCandidate(
                float score,
                int remaining,
                int slot,
                float bestScore,
                int bestRemaining,
                int bestSlot)
            {
                if (score > bestScore)
                    return true;
                if (score < bestScore)
                    return false;
                if (remaining != bestRemaining)
                    return remaining > bestRemaining;
                return slot < bestSlot;
            }

            // ------------------------------------------------------------ safety net

            /// <summary>
            /// Should any land cell survive every phase, it still gets the biome that suits it best so
            /// the field never ends up with an unowned cell.
            /// </summary>
            private void AssignStragglers()
            {
                for (var cell = 0; cell < _assignment.Length; cell++)
                {
                    if (!_eligible[cell] || _assignment[cell] != -1)
                        continue;

                    var slot = PickBestSlotForCell(cell);
                    if (slot < 0)
                        continue;
                    _assignment[cell] = _biomes[slot];
                }
            }

            private int PickBestSlotForCell(int cell)
            {
                var bestSlot = -1;
                var bestScore = 0f;
                for (var slot = 0; slot < _biomes.Count; slot++)
                {
                    var score = Suitability(cell, slot);
                    if (bestSlot >= 0 && score <= bestScore)
                        continue;
                    bestSlot = slot;
                    bestScore = score;
                }

                return bestSlot;
            }

            // ------------------------------------------------------------ cell plumbing

            private void Assign(Region region, int cell)
            {
                var slot = region.Slot;
                _assignment[cell] = _biomes[slot];
                _assigned[slot]++;
                PushNeighbours(region, cell);
            }

            private void PushNeighbours(Region region, int cell)
            {
                var width = _field.Width;
                var height = _field.Height;
                var x = cell % width;
                var z = cell / width;
                TryPush(region, cell - 1, x > 0);
                TryPush(region, cell + 1, x < width - 1);
                TryPush(region, cell - width, z > 0);
                TryPush(region, cell + width, z < height - 1);
            }

            private void TryPush(Region region, int neighbour, bool inBounds)
            {
                if (!inBounds || !_eligible[neighbour] || _assignment[neighbour] != -1)
                    return;
                region.Heap.Push(
                    neighbour,
                    FrontierScore(region, neighbour),
                    _tieBreak[neighbour]);
            }

            /// <summary>
            /// Habitat fit plus a compactness term: a frontier cell that already touches the region
            /// scores higher, so regions fill inward into solid blobs instead of throwing tentacles.
            /// Cells are pushed again whenever another neighbour joins the region, which raises the
            /// term and lets the heap replace the weaker entry on its own.
            /// </summary>
            /// <remarks>
            /// The per-slot border noise is added here and nowhere else: seeds and island back-fill
            /// keep following real habitat, while the seam itself bends instead of running along the
            /// square 4-connected growth front.
            /// </remarks>
            private float FrontierScore(Region region, int cell)
            {
                var score = Suitability(cell, region.Slot) + _borderNoise.Sample(cell, region.Slot);
                if (_compactnessBias <= 0f)
                    return score;

                return score + _compactnessBias * (SameRegionNeighbours(region, cell) * 0.25f);
            }

            private int SameRegionNeighbours(Region region, int cell)
            {
                var record = _biomes[region.Slot];
                var width = _field.Width;
                var height = _field.Height;
                var x = cell % width;
                var z = cell / width;
                var count = 0;
                if (x > 0 && _assignment[cell - 1] == record)
                    count++;
                if (x < width - 1 && _assignment[cell + 1] == record)
                    count++;
                if (z > 0 && _assignment[cell - width] == record)
                    count++;
                if (z < height - 1 && _assignment[cell + width] == record)
                    count++;
                return count;
            }

            private bool PopBestFrontier(Region region, out int cell)
            {
                while (region.Heap.TryPop(out cell))
                {
                    if (_assignment[cell] == -1)
                        return true;
                }

                cell = -1;
                return false;
            }

            private float Suitability(int cell, int slot) =>
                _field.Weights[_field.WeightIndex(cell, _biomes[slot])];
        }
    }
}
