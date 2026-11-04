// One placed plot's staged crop display: reads once on enable and after a stage or job refresh, never per frame.
using System;
using System.Collections.Generic;
using UnityEngine;
using Zombera.Farming;

namespace Zombera.World.Farming
{
    [DisallowMultipleComponent]
    public sealed class CropPlotVisual : MonoBehaviour
    {
        private const int MaxPlants = 9;
        private const int PlantsPerRow = 3;

        [Serializable]
        private sealed class CropVisuals
        {
            [SerializeField] private string _cropId = string.Empty;
            [SerializeField] private GameObject[] _stagePrefabs = new GameObject[5];

            public string CropId => _cropId ?? string.Empty;

            public GameObject PrefabFor(CropStage stage)
            {
                var index = (int)stage;
                return _stagePrefabs != null && index >= 0 && index < _stagePrefabs.Length
                    ? _stagePrefabs[index]
                    : null;
            }
        }

        private static readonly List<CropPlotVisual> Active = new List<CropPlotVisual>(32);
        private static bool _loggedMissingPrefab;

        [SerializeField] private long _plotId;
        [SerializeField] private float _plantSpacing = 0.7f;
        [SerializeField] private CropVisuals[] _crops = Array.Empty<CropVisuals>();

        private readonly List<GameObject> _plants = new List<GameObject>(MaxPlants);
        private FarmWorld _world;
        private string _shownCrop = string.Empty;
        private CropStage _shownStage = CropStage.Empty;
        private bool _subscribed;

        public long PlotId => _plotId;

        /// <summary>Base Building's later hookup calls this once with the structure id.</summary>
        public void Configure(long plotId)
        {
            _plotId = plotId;
        }

        private void OnEnable()
        {
            if (!Active.Contains(this))
            {
                Active.Add(this);
            }

            Rebind(FarmWorldHost.Instance?.World);
            Refresh();
        }

        private void OnDisable()
        {
            Active.Remove(this);
            Unsubscribe();
            Clear();
        }

        public static void RefreshFor(FarmWorld world, long plotId)
        {
            for (var i = 0; i < Active.Count; i++)
            {
                var visual = Active[i];
                if (visual == null || visual._plotId != plotId)
                {
                    continue;
                }

                visual.Rebind(world);
                visual.Refresh();
            }
        }

        public static void RefreshAll(FarmWorld world)
        {
            for (var i = 0; i < Active.Count; i++)
            {
                var visual = Active[i];
                if (visual == null)
                {
                    continue;
                }

                visual.Rebind(world);
                visual.Refresh();
            }
        }

        private void Rebind(FarmWorld world)
        {
            if (ReferenceEquals(_world, world) && _subscribed)
            {
                return;
            }

            Unsubscribe();
            _world = world;
            if (_world == null)
            {
                return;
            }

            _world.Field.StageChanged += OnStageChanged;
            _subscribed = true;
        }

        private void Unsubscribe()
        {
            if (_world != null && _subscribed)
            {
                _world.Field.StageChanged -= OnStageChanged;
            }

            _subscribed = false;
        }

        private void OnStageChanged(long plotId, CropStage stage)
        {
            if (plotId == _plotId)
            {
                Refresh();
            }
        }

        private void Refresh()
        {
            if (_world == null)
            {
                Rebind(FarmWorldHost.Instance?.World);
            }

            if (_world == null || !_world.Field.TryGetPlot(_plotId, out var view) || view.IsEmpty)
            {
                Clear();
                return;
            }

            var count = CountFor(view.Stage);
            var prefab = PrefabFor(view.CropId, view.Stage);
            if (prefab == null)
            {
                Clear();
                WarnMissingPrefabOnce(view.CropId, view.Stage);
                return;
            }

            if (_shownCrop == view.CropId && _shownStage == view.Stage && _plants.Count == count)
            {
                return;
            }

            Clear();
            _shownCrop = view.CropId;
            _shownStage = view.Stage;
            for (var i = 0; i < count; i++)
            {
                var plant = Instantiate(prefab, transform);
                plant.transform.localPosition = PlantPosition(i);
                plant.transform.localRotation = Quaternion.identity;
                _plants.Add(plant);
            }
        }

        private GameObject PrefabFor(string cropId, CropStage stage)
        {
            if (_crops == null)
            {
                return null;
            }

            for (var i = 0; i < _crops.Length; i++)
            {
                var crop = _crops[i];
                if (crop != null && string.Equals(crop.CropId, cropId, StringComparison.Ordinal))
                {
                    return crop.PrefabFor(stage);
                }
            }

            return null;
        }

        private Vector3 PlantPosition(int index)
        {
            var row = index / PlantsPerRow;
            var column = index % PlantsPerRow;
            var spacing = _plantSpacing > 0.01f ? _plantSpacing : 0.7f;
            return new Vector3((column - 1) * spacing, 0f, (row - 1) * spacing);
        }

        private static int CountFor(CropStage stage)
        {
            switch (stage)
            {
                case CropStage.Planted:
                    return 1;
                case CropStage.Sprouting:
                    return 3;
                case CropStage.Growing:
                    return 6;
                case CropStage.Mature:
                    return MaxPlants;
                default:
                    return 0;
            }
        }

        private void Clear()
        {
            for (var i = 0; i < _plants.Count; i++)
            {
                if (_plants[i] != null)
                {
                    Destroy(_plants[i]);
                }
            }

            _plants.Clear();
            _shownCrop = string.Empty;
            _shownStage = CropStage.Empty;
        }

        private static void WarnMissingPrefabOnce(string cropId, CropStage stage)
        {
            if (_loggedMissingPrefab)
            {
                return;
            }

            _loggedMissingPrefab = true;
            Debug.LogWarning("[CropPlotVisual] No prefab is assigned for crop '" + cropId + "' at stage '" + stage +
                             "'; the plot shows nothing until the art step fills the stage table.");
        }
    }
}
