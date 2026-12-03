// Seeded starting condition and calendar exposure shared by the facade, plant and window systems.
using System;
using Godot;

namespace Zombera.GodotSpike
{
    public sealed partial class GodotKitBuildingStreamer
    {
        private float _decayExposure;
        private int[] _decaySceneIndices;

        internal static float DecayRoll(int seed, int record, int slot)
        {
            unchecked
            {
                uint h = (uint)seed * 0x9e3779b9u ^ (uint)record * 0x85ebca6bu ^ (uint)slot * 0xc2b2ae35u;
                h ^= h >> 16;
                h *= 0x7feb352du;
                h ^= h >> 15;
                h *= 0x846ca68bu;
                return ((h ^ (h >> 16)) >> 8) * (1f / 16777216f);
            }
        }

        private static int ConditionBand(int seed, int record) => (int)(DecayRoll(seed, record, -1) * 32f);
        internal static float WorldLotAge(int seed, int record, float exposure) =>
            Mathf.Lerp(0.04f + 0.82f * ConditionBand(seed, record) / 31f, 1f, exposure);

        private float DecayLotAge(int record) => WorldLotAge(_scene.Seed, record, _decayExposure);

        internal static bool WeatheredPaneRoll(int seed, int record, int window, float age) =>
            DecayRoll(seed, record, window) < 0.015f + 0.57f * age * age;

        private static int PaneSlot(int storey, int window) => unchecked(storey * 104729 + window);

        internal bool IsWeatheredRecordWindow(int record, int window) => IsWeatheredRecordWindow(record, 0, window);
        internal bool IsWeatheredRecordWindow(int record, int storey, int window) =>
            storey == 0 && record == _decayShop && window == _decayWindow ||
            WeatheredPaneRoll(_scene.Seed, record, PaneSlot(storey, window), DecayLotAge(record));

        internal bool IsWeatheredWindow(int building, int window) => IsWeatheredWindow(building, 0, window);
        internal bool IsWeatheredWindow(int building, int storey, int window)
        {
            if (window < 0 || storey < 0 || _scene?.Buildings == null || (uint)building >= (uint)_scene.Buildings.Count) return false;
            int record = FindRecordCached(_scene, building);
            return record >= 0 ? IsWeatheredRecordWindow(record, storey, window) :
                WeatheredPaneRoll(_scene.Seed, building, PaneSlot(storey, window), DecayLotAge(building));
        }

        private void IndexDecayLots()
        {
            // Both loaders retain rect order. WorldSim also omits zero-area rects.
            _decaySceneIndices = new int[_recs.Length];
            Array.Fill(_decaySceneIndices, -1);
            if (_scene?.Buildings == null) return;
            int scene = 0;
            for (int i = 0; i < _recs.Length && scene < _scene.Buildings.Count; i++)
            {
                var lot = _recs[i];
                if (lot.W <= 0.1f || lot.D <= 0.1f) continue;
                var sim = _scene.Buildings[scene++];
                if (Mathf.Abs(sim.X - lot.Cx) < 0.02f && Mathf.Abs(sim.Z - lot.Cz) < 0.02f)
                    _decaySceneIndices[i] = scene - 1;
            }
        }

        internal int DecaySceneIndexForRecord(int record) =>
            (uint)record < (uint)_decaySceneIndices.Length ? _decaySceneIndices[record] : -1;

        internal void SetWorldDecayExposure(float exposure)
        {
            if (_decayExposure == exposure) return;
            _decayExposure = exposure;
            InvalidateWindowDamage();
            InvalidateWorldVineAges();
        }
    }
}
