using System;
using System.Collections.Generic;
using UnityEngine;

namespace Zombera.World.CityPipeline.WorldBuilder
{
    public static partial class BiomeRegionAllocator
    {
        /// <summary>
        /// One allocation pass: connected-component analysis, separated seeding on the largest
        /// landmass, quota-aware growth, then island back-fill by suitability.
        /// </summary>
        private sealed partial class RegionGrowth
        {
            private readonly BiomeField _field;
            private readonly List<int> _biomes;
            private readonly bool[] _eligible;
            private readonly int[] _assignment;
            private readonly int[] _targets;
            private readonly int[] _floors;
            private readonly int[] _assigned;
            private readonly int _seed;
            private readonly float _compactnessBias;
            private readonly BorderNoise _borderNoise;

            private readonly List<Region> _regions = new();
            private readonly int[] _seeds;

            private int[] _labels;
            private uint[] _tieBreak;
            private int[] _componentCells;
            private int[] _componentStart;
            private int[] _componentCount;
            private int _componentTotal;

            public RegionGrowth(
                BiomeField field,
                List<int> biomes,
                bool[] eligible,
                int[] assignment,
                int[] targets,
                int[] floors,
                int seed,
                float compactnessBias,
                BorderNoise borderNoise)
            {
                _field = field;
                _biomes = biomes;
                _eligible = eligible;
                _assignment = assignment;
                _targets = targets;
                _floors = floors;
                _seed = seed;
                _compactnessBias = compactnessBias;
                _borderNoise = borderNoise;

                var slots = biomes.Count;
                _assigned = new int[slots];
                _seeds = new int[slots];
                for (var i = 0; i < slots; i++)
                    _seeds[i] = -1;
            }

            /// <summary>A single growing region; several regions may exist for one biome slot.</summary>
            private sealed class Region
            {
                public int Slot;
                public bool Exhausted;
                public readonly BiomeFrontierHeap Heap = new();
            }

            public void Run()
            {
                BuildTieBreaks();
                BuildComponents();
                SeedPrimaryComponent();
                GrowToFloors();
                GrowToTargets();
                FillRemainingComponents();
                AssignStragglers();
            }

            /// <summary>Seed-derived per-cell ordering key so identical scores never break by scan order.</summary>
            private void BuildTieBreaks()
            {
                var cellCount = _assignment.Length;
                _tieBreak = new uint[cellCount];
                var seed = unchecked((uint)_seed);
                for (var cell = 0; cell < cellCount; cell++)
                {
                    var x = (uint)cell * 0x9E3779B1u ^ seed * 0x85EBCA6Bu;
                    x ^= x >> 15;
                    x *= 0xC2B2AE35u;
                    x ^= x >> 13;
                    _tieBreak[cell] = x;
                }
            }

            // ------------------------------------------------------------ components

            private void BuildComponents()
            {
                var cellCount = _assignment.Length;
                _labels = new int[cellCount];
                for (var i = 0; i < cellCount; i++)
                    _labels[i] = -1;

                var queue = new int[cellCount];
                var sizes = new List<int>();
                var firstCell = new List<int>();
                for (var cell = 0; cell < cellCount; cell++)
                {
                    if (_labels[cell] >= 0 || !_eligible[cell])
                        continue;
                    sizes.Add(FloodFill(cell, sizes.Count, queue));
                    firstCell.Add(cell);
                }

                _componentTotal = sizes.Count;
                ApplyComponentRanks(sizes, firstCell);
                BuildComponentCellLists(cellCount);
            }

            private int FloodFill(int startCell, int label, int[] queue)
            {
                var width = _field.Width;
                var height = _field.Height;
                var head = 0;
                var tail = 0;
                queue[tail++] = startCell;
                _labels[startCell] = label;

                while (head < tail)
                {
                    var cell = queue[head++];
                    var x = cell % width;
                    var z = cell / width;
                    TryEnqueue(cell - 1, x > 0, label, queue, ref tail);
                    TryEnqueue(cell + 1, x < width - 1, label, queue, ref tail);
                    TryEnqueue(cell - width, z > 0, label, queue, ref tail);
                    TryEnqueue(cell + width, z < height - 1, label, queue, ref tail);
                }

                return tail;
            }

            private void TryEnqueue(int neighbour, bool inBounds, int label, int[] queue, ref int tail)
            {
                if (!inBounds || !_eligible[neighbour] || _labels[neighbour] >= 0)
                    return;
                _labels[neighbour] = label;
                queue[tail++] = neighbour;
            }

            /// <summary>Relabels components so rank 0 is the largest landmass (ties: lowest cell).</summary>
            private void ApplyComponentRanks(List<int> sizes, List<int> firstCell)
            {
                if (_componentTotal <= 1)
                    return;

                var order = new int[_componentTotal];
                for (var i = 0; i < _componentTotal; i++)
                    order[i] = i;

                Array.Sort(order, (a, b) =>
                    sizes[b] != sizes[a] ? sizes[b] - sizes[a] : firstCell[a] - firstCell[b]);

                var rankOf = new int[_componentTotal];
                for (var rank = 0; rank < _componentTotal; rank++)
                    rankOf[order[rank]] = rank;

                for (var cell = 0; cell < _labels.Length; cell++)
                {
                    if (_labels[cell] >= 0)
                        _labels[cell] = rankOf[_labels[cell]];
                }
            }

            private void BuildComponentCellLists(int cellCount)
            {
                _componentStart = new int[_componentTotal];
                _componentCount = new int[_componentTotal];

                for (var cell = 0; cell < cellCount; cell++)
                {
                    if (_eligible[cell])
                        _componentCount[_labels[cell]]++;
                }

                var offset = 0;
                for (var rank = 0; rank < _componentTotal; rank++)
                {
                    _componentStart[rank] = offset;
                    offset += _componentCount[rank];
                }

                _componentCells = new int[offset];
                var cursor = new int[_componentTotal];
                for (var cell = 0; cell < cellCount; cell++)
                {
                    if (!_eligible[cell])
                        continue;
                    var rank = _labels[cell];
                    _componentCells[_componentStart[rank] + cursor[rank]++] = cell;
                }
            }

            // ------------------------------------------------------------ seeding

            private void SeedPrimaryComponent()
            {
                if (_componentTotal == 0)
                    return;

                var separationSq = ComputeSeparationSq(0);
                var order = BuildSlotOrderByDescendingTarget();
                for (var i = 0; i < order.Length; i++)
                {
                    var slot = order[i];
                    if (_targets[slot] <= 0)
                        continue;

                    var seed = PickSeparatedSeed(0, slot, separationSq);
                    if (seed < 0)
                        continue;

                    _seeds[slot] = seed;
                    var region = new Region { Slot = slot };
                    _regions.Add(region);
                    Assign(region, seed);
                }
            }

            private int[] BuildSlotOrderByDescendingTarget()
            {
                var order = new int[_biomes.Count];
                for (var i = 0; i < order.Length; i++)
                    order[i] = i;

                Array.Sort(order, (a, b) =>
                    _targets[a] != _targets[b] ? _targets[b] - _targets[a] : _biomes[a] - _biomes[b]);
                return order;
            }

            private long ComputeSeparationSq(int component)
            {
                var side = Mathf.Sqrt(_componentCount[component] / (float)Mathf.Max(1, _biomes.Count));
                var minSeparation = Mathf.Max(4f, side * 0.5f);
                return (long)(minSeparation * minSeparation);
            }

            /// <summary>
            /// Best separated candidate inside a component: the most suitable unowned cell that keeps
            /// its distance from every already-chosen seed, falling back to the most suitable cell
            /// overall when the habitat cannot honour the separation.
            /// </summary>
            private int PickSeparatedSeed(int component, int slot, long separationSq)
            {
                var start = _componentStart[component];
                var count = _componentCount[component];
                var hasSeeds = HasChosenSeed();

                var bestCell = -1;
                var bestScore = 0f;
                var separatedCell = -1;
                var separatedScore = 0f;

                for (var i = 0; i < count; i++)
                {
                    var cell = _componentCells[start + i];
                    if (_assignment[cell] != -1)
                        continue;

                    var score = Suitability(cell, slot);
                    if (IsBetterCandidate(score, cell, bestScore, bestCell))
                    {
                        bestScore = score;
                        bestCell = cell;
                    }

                    if (!hasSeeds || !IsBetterCandidate(score, cell, separatedScore, separatedCell))
                        continue;
                    if (!IsSeparated(cell, separationSq))
                        continue;

                    separatedScore = score;
                    separatedCell = cell;
                }

                return separatedCell >= 0 ? separatedCell : bestCell;
            }

            private bool HasChosenSeed()
            {
                for (var i = 0; i < _seeds.Length; i++)
                {
                    if (_seeds[i] >= 0)
                        return true;
                }

                return false;
            }

            private bool IsSeparated(int cell, long separationSq)
            {
                var width = _field.Width;
                var cx = cell % width;
                var cz = cell / width;
                for (var i = 0; i < _seeds.Length; i++)
                {
                    var seed = _seeds[i];
                    if (seed < 0)
                        continue;
                    var dx = seed % width - cx;
                    var dz = seed / width - cz;
                    if ((long)dx * dx + (long)dz * dz < separationSq)
                        return false;
                }

                return true;
            }

            private static bool IsBetterCandidate(float score, int cell, float bestScore, int bestCell)
            {
                if (bestCell < 0)
                    return true;
                if (score > bestScore)
                    return true;
                if (score < bestScore)
                    return false;
                return cell < bestCell;
            }
        }
    }
}
