// Scope: the parked-car index — parallel arrays, lazy first build after join, a 10 s miss-driven refresh and owned cars.
using System;
using UnityEngine;
using Zombera.Driving;
using Zombera.World.Roads;

namespace Zombera.World.Vehicles
{
    public sealed partial class VehicleDrivingService
    {
        private const int InitialIndexCapacity = 1024;
        private const float IndexRefreshIntervalSeconds = 10f;
        private const float IndexMissRadiusMeters = 30f;
        private const string ParkedCarsRootName = "ParkedCars";
        private const string TilePrefix = "Tile_";

        private Transform[] _carTransforms = new Transform[InitialIndexCapacity];
        private DrivableVehicle[] _carVehicles = new DrivableVehicle[InitialIndexCapacity];
        private VehicleFootprint[] _carFootprints = new VehicleFootprint[InitialIndexCapacity];
        private float[] _carX = new float[InitialIndexCapacity];
        private float[] _carZ = new float[InitialIndexCapacity];
        private float[] _carYaw = new float[InitialIndexCapacity];
        private float[] _carHalfWidth = new float[InitialIndexCapacity];
        private float[] _carHalfLength = new float[InitialIndexCapacity];
        private int _indexCapacity = InitialIndexCapacity;
        private int _indexCount;
        private bool _indexBuilt;
        private bool _indexDirty = true;
        private float _nextIndexRefresh;
        private Transform _parkedCarsRoot;

        /// <summary>Number of cars the last index build found, parked plus owned. Builds the index on first read.</summary>
        public int IndexCount
        {
            get
            {
                EnsureIndex();
                return _indexCount;
            }
        }

        /// <summary>
        ///     Nearest car whose oriented rectangle is within <paramref name="reach" />. On a miss, rebuilds the
        ///     index at most once every ten seconds when no car at all is within 30 m (a tile arrived late).
        /// </summary>
        public bool TryPickNearest(float actorX, float actorZ, float reach, out int index, out float distance)
        {
            EnsureIndex();
            index = PickNearest(actorX, actorZ, reach, out distance);
            if (index >= 0) return true;
            if (Time.time < _nextIndexRefresh) return false;

            _nextIndexRefresh = Time.time + IndexRefreshIntervalSeconds;
            if (PickNearest(actorX, actorZ, IndexMissRadiusMeters, out _) >= 0) return false;

            RebuildIndex();
            index = PickNearest(actorX, actorZ, reach, out distance);
            return index >= 0;
        }

        /// <summary>The car transform for an index entry; owned cars also have a <see cref="DrivableVehicle" />.</summary>
        public bool TryGetIndexTransform(int index, out Transform car)
        {
            car = null;
            if (index < 0 || index >= _indexCount) return false;

            car = _carTransforms[index];
            return car != null;
        }

        /// <summary>The owned vehicle for an index entry, or false for a still-parked (never taken) car.</summary>
        public bool TryGetIndexVehicle(int index, out DrivableVehicle vehicle)
        {
            vehicle = null;
            if (index < 0 || index >= _indexCount) return false;

            vehicle = _carVehicles[index];
            return vehicle != null;
        }

        /// <summary>The driver-side door point, grounded, for the provider's approach target and the probe warp.</summary>
        public bool TryGetIndexDriverDoor(int index, out Vector3 door)
        {
            door = default;
            if (index < 0 || index >= _indexCount) return false;

            var car = _carTransforms[index];
            if (car == null) return false;

            VehicleExitPlanner.DriverDoor(
                _carX[index],
                _carZ[index],
                _carYaw[index],
                in _carFootprints[index],
                VehicleExitPlanner.DefaultClearance,
                out var x,
                out var z);

            var fallbackY = car.position.y;
            var y = CityTerrainFootprintFlattener.SampleGroundHeight(new Vector2(x, z), null, fallbackY);
            door = new Vector3(x, y, z);
            return true;
        }

        private void MarkIndexDirty()
        {
            _indexDirty = true;
        }

        private void EnsureIndex()
        {
            if (_indexBuilt && !_indexDirty) return;

            RebuildIndex();
        }

        private void RebuildIndex()
        {
            _indexBuilt = true;
            _indexDirty = false;
            _indexCount = 0;

            var parkedRoot = ResolveParkedCarsRoot();
            if (parkedRoot != null) EnumerateParkedCars(parkedRoot);
            AddOwnedCars();

            _nextIndexRefresh = Time.time + IndexRefreshIntervalSeconds;
        }

        private Transform ResolveParkedCarsRoot()
        {
            if (_parkedCarsRoot != null) return _parkedCarsRoot;

            var network = GameObject.Find(ProceduralRoadNetworkNames.NetworkRoot);
            _parkedCarsRoot = network != null ? network.transform.Find(ParkedCarsRootName) : null;
            return _parkedCarsRoot;
        }

        private void EnumerateParkedCars(Transform parkedRoot)
        {
            var childCount = parkedRoot.childCount;
            for (var i = 0; i < childCount; i++)
            {
                var child = parkedRoot.GetChild(i);
                if (child == null) continue;

                if (child.name.StartsWith(TilePrefix, StringComparison.Ordinal))
                {
                    EnumerateTileBucket(child);
                    continue;
                }

                AddParkedCar(child);
            }
        }

        private void EnumerateTileBucket(Transform bucket)
        {
            var childCount = bucket.childCount;
            for (var i = 0; i < childCount; i++)
            {
                AddParkedCar(bucket.GetChild(i));
            }
        }

        private void AddParkedCar(Transform car)
        {
            if (car == null) return;
            if (car.GetComponent<DrivableVehicle>() != null) return;

            var modelName = VehicleBounds.ResolveModelName(car);
            if (IsBike(modelName, car.name)) return;

            var footprint = VehicleBounds.ComputeFootprint(car);
            AddIndexEntry(car, null, in footprint);
        }

        private void AddOwnedCars()
        {
            for (var i = _ownedVehicles.Count - 1; i >= 0; i--)
            {
                if (_ownedVehicles[i] == null) _ownedVehicles.RemoveAt(i);
            }

            for (var i = 0; i < _ownedVehicles.Count; i++)
            {
                var vehicle = _ownedVehicles[i];
                var car = vehicle != null ? vehicle.transform : null;
                if (car == null) continue;

                var footprint = vehicle.Footprint;
                AddIndexEntry(car, vehicle, in footprint);
            }
        }

        private void AddIndexEntry(Transform car, DrivableVehicle vehicle, in VehicleFootprint footprint)
        {
            EnsureIndexCapacity();

            var index = _indexCount;
            _carTransforms[index] = car;
            _carVehicles[index] = vehicle;
            _carFootprints[index] = footprint;
            _carX[index] = car.position.x;
            _carZ[index] = car.position.z;
            _carYaw[index] = car.eulerAngles.y * Mathf.Deg2Rad;
            _carHalfWidth[index] = footprint.HalfWidth;
            _carHalfLength[index] = footprint.HalfLength;
            _indexCount++;
        }

        private void EnsureIndexCapacity()
        {
            if (_indexCount < _indexCapacity) return;

            var nextCapacity = _indexCapacity * 2;
            Array.Resize(ref _carTransforms, nextCapacity);
            Array.Resize(ref _carVehicles, nextCapacity);
            Array.Resize(ref _carFootprints, nextCapacity);
            Array.Resize(ref _carX, nextCapacity);
            Array.Resize(ref _carZ, nextCapacity);
            Array.Resize(ref _carYaw, nextCapacity);
            Array.Resize(ref _carHalfWidth, nextCapacity);
            Array.Resize(ref _carHalfLength, nextCapacity);
            _indexCapacity = nextCapacity;
        }

        private int PickNearest(float actorX, float actorZ, float reach, out float distance)
        {
            return VehicleCandidatePicker.PickNearest(
                actorX,
                actorZ,
                _carX,
                _carZ,
                _carYaw,
                _carHalfWidth,
                _carHalfLength,
                _indexCount,
                reach,
                out distance);
        }

        private static bool IsBike(string modelName, string rootName)
        {
            return VehicleModelResolver.IsBike(modelName) || VehicleModelResolver.IsBike(rootName);
        }
    }
}
