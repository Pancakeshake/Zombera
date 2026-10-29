using UnityEngine;
using Zombera.Environment;
using Zombera.World.Crowd;
using Zombera.World.Traffic;

namespace Zombera.World.Population
{
    /// <summary>
    ///     Materialisation half of the host: it chooses the crowd materialiser when a
    ///     <see cref="CivilianCrowdSystem" /> exists (logging otherwise), builds the per-step context, and
    ///     exposes the city records to the planner through <see cref="IPopulationCityViewProvider" />.
    /// </summary>
    public sealed partial class PopulationService : IPopulationCityViewProvider
    {
        int IPopulationCityViewProvider.CityCount => _cities.Count;

        bool IPopulationCityViewProvider.TryGetCity(int index, out PopulationCityView view)
        {
            view = default;
            if (index < 0 || index >= _cities.Count) return false;
            view = ViewOf(_cities[index]);
            return view.IsValid;
        }

        bool IPopulationCityViewProvider.TryFindPerson(int personId, out PopulationCityView view, out int personIndex)
        {
            view = default;
            if (!TryResolvePerson(personId, out var city, out personIndex)) return false;
            view = ViewOf(city);
            return true;
        }

        private static PopulationCityView ViewOf(CityRuntime city)
        {
            return new PopulationCityView(city.Id, city.Store, city.Zones, city.Settlement.CenterX,
                city.Settlement.CenterZ, city.Settlement.HalfExtentX, city.Settlement.HalfExtentZ,
                city.PlannerSeed);
        }

        private PopulationUpdateContext BuildUpdateContext(float focusX, float focusZ, float facingX, float facingZ,
            bool hasFacing)
        {
            var hour = 12f;
            var clock = DayNightController.Instance;
            if (clock != null) hour = Mathf.Clamp01(clock.NormalizedTime) * 24f;
            return new PopulationUpdateContext(_cities.Count, _nowSeconds, focusX, focusZ, facingX, facingZ, hasFacing,
                hour);
        }

        private IPopulationMaterializer CreateMaterializer()
        {
            var crowd = FindFirstObjectByType<CivilianCrowdSystem>();
            if (crowd == null)
            {
                Debug.Log("[Population] no CivilianCrowdSystem; the logging materializer keeps counts only.");
                return new LoggingPopulationMaterializer { LogIntervalSeconds = _materializerLogSeconds };
            }

            var catalog = CivilianCrowdCatalog.LoadFromResources();
            if (catalog == null) catalog = Resources.Load<CivilianCrowdCatalog>(CivilianCrowdCatalog.ResourcesPath);
            if (catalog == null || catalog.Count == 0)
            {
                Debug.LogWarning("[Population] the crowd catalog is empty; keeping counts without spawning.");
                return new LoggingPopulationMaterializer { LogIntervalSeconds = _materializerLogSeconds };
            }

            var traffic = FindFirstObjectByType<TrafficSystem>();
            var proxy = gameObject.GetComponent<PopulationProxyRenderer>();
            if (proxy == null) proxy = gameObject.AddComponent<PopulationProxyRenderer>();
            proxy.Initialize(catalog, MaxCityPersonCount());
            var zombies = PopulationZombieMaterializerFactory.Create();
            _bodies = new CrowdBodyCatalog(catalog);
            Debug.Log("[Population] crowd materializer active: bodies=" + catalog.Count + ", traffic=" +
                      (traffic != null) + ", zombie materializer=" + (zombies != null && zombies.IsAvailable) +
                      ", maxCivilians=" + CrowdPopulationMaterializer.RuntimeMaxCivilians + ".");
            return new CrowdPopulationMaterializer(crowd, traffic, this, _bodies, _seed, proxy,
                zombies);
        }

        /// <summary>Largest city record count, so the proxy renderer's per-person arrays are sized once at bootstrap.</summary>
        private int MaxCityPersonCount()
        {
            var max = 0;
            for (var i = 0; i < _cities.Count; i++)
            {
                var store = _cities[i].Store;
                if (store != null) max = Mathf.Max(max, store.PersonCount);
            }

            return max;
        }
    }
}
