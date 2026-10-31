#region

using System.Collections.Generic;
using UnityEngine;
using Zombera.BaseBuilding;
using Zombera.Core;

#endregion

namespace Zombera.Systems
{
    /// <summary>
    ///     Coordinates base building jobs and tracks completed structures.
    /// </summary>
    public sealed class BaseManager : MonoBehaviour, IGameSystem
    {
        private const float BuildGridSizeMeters = 3f;
        private const float BuildRotationSnapDegrees = 90f;

        private readonly List<string> _completedBuildingIds = new();
        public IReadOnlyList<string> CompletedBuildingIds => _completedBuildingIds;

        public bool IsInitialized { get; private set; }

        public void Initialize()
        {
            if (IsInitialized) return;

            IsInitialized = true;
            CoreEventBus.Instance?.Subscribe<BuildingCompletedEvent>(OnBuildingCompleted);
        }

        public void Shutdown()
        {
            if (!IsInitialized) return;

            IsInitialized = false;
            CoreEventBus.Instance?.Unsubscribe<BuildingCompletedEvent>(OnBuildingCompleted);
            _completedBuildingIds.Clear();
        }

        public BaseStorage GetBaseStorage()
        {
            return null;
        }

        public Vector3 GetSnappedBuildPosition(Vector3 worldPosition)
        {
            var step = Mathf.Max(0.1f, BuildGridSizeMeters);
            worldPosition.x = Mathf.Round(worldPosition.x / step) * step;
            worldPosition.z = Mathf.Round(worldPosition.z / step) * step;
            return worldPosition;
        }

        public float GetSnappedBuildYaw(float yawDegrees)
        {
            var step = Mathf.Max(1f, BuildRotationSnapDegrees);
            return Mathf.Round(yawDegrees / step) * step;
        }

        private void OnBuildingCompleted(BuildingCompletedEvent gameEvent)
        {
            if (string.IsNullOrWhiteSpace(gameEvent.BuildingId)) return;

            if (!_completedBuildingIds.Contains(gameEvent.BuildingId)) _completedBuildingIds.Add(gameEvent.BuildingId);
        }
    }
}