// GameSimDriver.cs — Thin Unity MonoBehaviour adapter stepping Zombera.Sim.Runtime.GameSimWorld via
// FixedTickAccumulator + GameSimTuningAsset + optional Gate G5 RecordedPortTrace recording.

using UnityEngine;
using Zombera.Core;
using Zombera.Sim;
using Zombera.Sim.Runtime;

namespace Zombera.Systems
{
    [AddComponentMenu("Zombera/Sim/Game Sim Driver")]
    [DisallowMultipleComponent]
    public sealed class GameSimDriver : MonoBehaviour
    {
        [SerializeField] private int _worldSeed = 1;
        [SerializeField] private GameSimTuningAsset _tuningAsset;
        [SerializeField] private bool _recordPortTrace;

        private FixedTickAccumulator _accumulator;
        private GameSimWorld _world;
        private RecordedPortTrace _trace;
        private GameSimTickSummary _lastSummary;

        public GameSimWorld World => _world;
        public GameSimTickSummary LastSummary => _lastSummary;
        public RecordedPortTrace RecordedTrace => _trace;

        private void Awake()
        {
            Initialize(_worldSeed, _tuningAsset != null ? _tuningAsset.Tuning : new GameSimTuning());
        }

        public void Initialize(int seed, GameSimTuning tuning)
        {
            _worldSeed = seed;
            var cfg = (tuning ?? new GameSimTuning()).Clone();
            cfg.ClampInPlace();
            _accumulator = new FixedTickAccumulator(cfg.FixedTickSeconds, 4);
            _world = new GameSimWorld(seed, cfg);
            if (_recordPortTrace)
            {
                _trace = new RecordedPortTrace();
                _world.AttachPortRecorder(_trace);
            }
        }

        private void Update()
        {
            if (_world == null || _accumulator == null) return;
            var state = GameManagerGateway.Instance != null ? GameManagerGateway.Instance.CurrentState : GameState.MainMenu;
            if (state != GameState.Playing) return;

            var steps = _accumulator.ConsumeSteps(Time.deltaTime);
            for (var i = 0; i < steps; i++)
                _lastSummary = _world.StepOneTick();
        }
    }
}
