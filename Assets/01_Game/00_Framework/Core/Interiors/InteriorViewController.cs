// Owns the focus-driven interior view state: which house is cut open, which storey the camera is looking at,
// and the chunk render plan that follows from it. One transition per tick; entering a different house leaves
// on one tick and enters on the next, so the host never has to undo and apply in the same frame. Pure.

using System;
using System.Collections.Generic;

namespace Zombera.Interiors
{
    public enum InteriorViewTransitionKind : byte
    {
        None = 0,
        Entered = 1,
        StoreyChanged = 2,
        Exited = 3,
    }

    /// <summary>One applied view change. <see cref="Kind"/> None carries no data.</summary>
    public readonly struct InteriorViewTransition
    {
        public readonly InteriorViewTransitionKind Kind;
        public readonly int HouseId;
        public readonly int Storey;
        public readonly int StoreyCount;

        public InteriorViewTransition(InteriorViewTransitionKind kind, int houseId, int storey, int storeyCount)
        {
            Kind = kind;
            HouseId = houseId;
            Storey = storey;
            StoreyCount = storeyCount;
        }

        public bool HasTransition => Kind != InteriorViewTransitionKind.None;
    }

    public sealed class InteriorViewController
    {
        /// <summary>House id 0 is the registry's "no house" sentinel.</summary>
        public const int OutsideHouse = 0;

        private const int NoHouse = -1;

        private readonly List<HouseSwapRequest> _requests = new(4);
        private HouseChunkRender[] _chunks = new HouseChunkRender[8];

        private int _houseId = NoHouse;
        private int _storey;
        private int _storeyCount;
        private int _chunkCount;

        public int HouseId => _houseId;

        public int Storey => _storey;

        public int StoreyCount => _storeyCount;

        public bool IsInside => _houseId > NoHouse;

        /// <summary>Storeys 0..StoreyCount-1 then the roof at index StoreyCount. 0 while outside.</summary>
        public int ChunkCount => _chunkCount;

        /// <summary>Outside the proxy renders normally; inside it is hidden to ShadowsOnly.</summary>
        public HouseChunkRender ShellRender =>
            IsInside ? HouseChunkRender.ShadowsOnly : HouseChunkRender.Visible;

        /// <summary>Render state of chunk <paramref name="index"/>; the roof is index <see cref="StoreyCount"/>.</summary>
        public HouseChunkRender ChunkRenderAt(int index)
        {
            if (index < 0 || index >= _chunkCount) return HouseChunkRender.Unloaded;
            return _chunks[index];
        }

        /// <summary>
        ///     Advances the view one tick. <paramref name="focusHouseId"/> 0 (or negative) means outside every
        ///     house. Returns at most one transition; a house-to-house move emits Exited now and Entered next tick.
        /// </summary>
        public InteriorViewTransition Tick(int focusHouseId, int focusStorey, int storeyCount)
        {
            var inside = TryNormalise(focusHouseId, focusStorey, storeyCount,
                out var houseId, out var storey, out var count);

            if (!inside) return LeaveIfInside();
            if (_houseId == houseId) return SameHouse(storey, count);
            if (_houseId > NoHouse) return ExitForHouseSwap();

            Enter(houseId, storey, count);
            return new InteriorViewTransition(InteriorViewTransitionKind.Entered, _houseId, _storey, _storeyCount);
        }

        private InteriorViewTransition SameHouse(int storey, int count)
        {
            if (storey == _storey && count == _storeyCount) return default;

            _storey = storey;
            _storeyCount = count;
            RebuildPlan();
            return new InteriorViewTransition(InteriorViewTransitionKind.StoreyChanged, _houseId, _storey, _storeyCount);
        }

        private InteriorViewTransition LeaveIfInside()
        {
            if (_houseId <= NoHouse) return default;

            var houseId = _houseId;
            Leave();
            return new InteriorViewTransition(InteriorViewTransitionKind.Exited, houseId, 0, 0);
        }

        private InteriorViewTransition ExitForHouseSwap()
        {
            var houseId = _houseId;
            Leave();
            return new InteriorViewTransition(InteriorViewTransitionKind.Exited, houseId, 0, 0);
        }

        private static bool TryNormalise(
            int houseId, int storey, int storeyCount, out int normalisedId, out int normalisedStorey, out int normalisedCount)
        {
            normalisedId = NoHouse;
            normalisedStorey = 0;
            normalisedCount = 0;
            if (houseId <= OutsideHouse || storeyCount <= 0) return false;

            normalisedId = houseId;
            normalisedCount = storeyCount;
            normalisedStorey = storey < 0 ? 0 : storey >= storeyCount ? storeyCount - 1 : storey;
            return true;
        }

        private void Enter(int houseId, int storey, int count)
        {
            _houseId = houseId;
            _storey = storey;
            _storeyCount = count;
            RebuildPlan();
        }

        private void Leave()
        {
            _houseId = NoHouse;
            _storey = 0;
            _storeyCount = 0;
            _chunkCount = 0;
            _requests.Clear();
        }

        private void RebuildPlan()
        {
            var wanted = _storeyCount + 1;
            if (_chunks.Length < wanted) Array.Resize(ref _chunks, wanted);
            _chunkCount = wanted;

            for (var i = 0; i < _chunkCount; i++) _chunks[i] = HouseChunkRender.Unloaded;

            _requests.Clear();
            HouseChunkRequestPlanner.Plan(_houseId, _storey, _storeyCount, null, null, null, null, null, _requests);

            for (var i = 0; i < _requests.Count; i++)
            {
                var chunkStorey = _requests[i].storey;
                if (chunkStorey < 0 || chunkStorey >= _storeyCount) continue;
                _chunks[chunkStorey] = HouseCutawayRules.ChunkRender(chunkStorey, _storey);
            }
        }
    }
}
