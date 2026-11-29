// Scope: F1a world fire - structure-to-structure spread. Once per spread step, burning structure fires roll
// FireSpread against nearby building pieces; the roll state rides the fire save (FireSaveCodec v2).
using System.Collections.Generic;
using UnityEngine;
using Zombera.Building;
using Zombera.BuildingSystem;
using Zombera.Fire;

namespace Zombera.World.Fire
{
    public sealed partial class FireDirector
    {
        // shortcut: at most 64 pieces take part in one step (burning ones first), raise it if big bases stop spreading.
        private const int MaxSpreadNodes = 64;

        private readonly FireSpreadNode[] _spreadNodes = new FireSpreadNode[MaxSpreadNodes];
        private readonly FireSource[] _spreadSources = new FireSource[MaxSpreadNodes];
        private readonly int[] _spreadIgnited = new int[8];
        private readonly List<PlayerStructure> _spreadStructures = new(64);
        private FireSpreadState _spreadState;
        private int _spreadGeneration = -1;
        private int _spreadNodeCount;

        internal FireSpreadState SpreadState => _spreadState;

        private void TickSpread(double nowGameHour, float rain01)
        {
            SyncSpreadStateFromSave();
            var tuning = FireSpreadTuning.Default;
            if (FireSpread.StepIndex(tuning, nowGameHour) <= _spreadState.LastStep) return;

            CollectSpreadNodes(tuning, rain01);
            var count = FireSpread.Step(ref _spreadState, tuning, nowGameHour, _spreadNodes, _spreadNodeCount, _spreadIgnited);
            for (var i = 0; i < count; i++) _spreadSources[_spreadIgnited[i]].Ignite(1f);
        }

        private void SyncSpreadStateFromSave()
        {
            if (_spreadGeneration != FireSaveCache.Generation)
            {
                _spreadGeneration = FireSaveCache.Generation;
                _spreadState = FireSaveCache.Spread;
            }

            // The world seed can arrive after the first tick; a saved seed always wins.
            if (_spreadState.Seed == 0) _spreadState.Seed = ProceduralWorldSession.WorldSeed;
        }

        private void CollectSpreadNodes(FireSpreadTuning tuning, float rain01)
        {
            _spreadNodeCount = 0;
            var copied = false;
            for (var i = 0; i < _sources.Count; i++)
            {
                var source = _sources[i];
                if (source == null || !source.IsStructure || source.Phase != FirePhase.Burning) continue;
                var structure = source.GetComponentInParent<PlayerStructure>();
                if (structure == null) continue;
                // Already a node when an earlier fire found it as a neighbour; it still spreads its own neighbours.
                if (IndexOfSpreadSource(source) < 0 && !TryAddSpreadNode(tuning, structure, source, rain01)) continue;
                if (!copied) PlayerStructureRegistry.CopyAll(_spreadStructures);
                copied = true;
                AddSpreadNeighbours(tuning, structure.transform.position, rain01);
            }
        }

        private void AddSpreadNeighbours(FireSpreadTuning tuning, Vector3 origin, float rain01)
        {
            var radiusSqr = tuning.Radius * tuning.Radius;
            for (var i = 0; i < _spreadStructures.Count; i++)
            {
                var structure = _spreadStructures[i];
                if (structure == null || (structure.transform.position - origin).sqrMagnitude > radiusSqr) continue;
                var source = structure.GetComponentInChildren<FireSource>(true);
                if (source != null && source.IsStructure) TryAddSpreadNode(tuning, structure, source, rain01);
            }
        }

        private bool TryAddSpreadNode(FireSpreadTuning tuning, PlayerStructure structure, FireSource source, float rain01)
        {
            if (_spreadNodeCount >= MaxSpreadNodes || IndexOfSpreadSource(source) >= 0) return false;
            if (structure.Health == null || structure.Health.IsDestroyed) return false;
            if (!BuildCatalog.TryGet(structure.DefId, out var def) || !def.SupportsTier(structure.Tier)) return false;

            var burning = source.Phase == FirePhase.Burning;
            var position = structure.transform.position;
            var node = FireSpreadNodes.Make(tuning, structure.StructureId, position.x, position.z,
                def.MaterialClassAt(structure.Tier), source.Tuning.Sheltered, rain01, burning);
            // A fire that is igniting or dying is lit already; it must not be lit a second time.
            if (!burning && source.Phase != FirePhase.Out) node.Flammability01 = 0f;

            _spreadNodes[_spreadNodeCount] = node;
            _spreadSources[_spreadNodeCount] = source;
            _spreadNodeCount++;
            return true;
        }

        private int IndexOfSpreadSource(FireSource source)
        {
            for (var i = 0; i < _spreadNodeCount; i++)
            {
                if (_spreadSources[i] == source) return i;
            }

            return -1;
        }
    }
}
