#region

using System.Collections.Generic;
using System.Linq;
using UnityEngine;
using Zombera.Core;
using Zombera.Data;

#endregion

// ReSharper disable Unity.PerformanceCriticalCodeInvocation
// ReSharper disable Unity.PerformanceCriticalCodeNullComparison
// ReSharper disable MemberCanBePrivate.Global

namespace Zombera.BaseBuilding
{
    /// <summary>
    ///     Tracks material delivery and work progress for a blueprint.
    /// </summary>
    public sealed class ConstructionJob : MonoBehaviour
    {
        [SerializeField] private float requiredMaterials = 100f;
        [SerializeField] private float requiredWork = 100f;

        private static readonly List<ConstructionJob> ActiveList = new();
        private static readonly Dictionary<int, ConstructionJob> ActiveById = new();

        private int _registryIndex = -1;

        public Blueprint TargetBlueprint { get; private set; }
        public float DeliveredMaterials { get; private set; }
        public float WorkProgress { get; private set; }
        public bool IsCompleted { get; private set; }

        public bool HasAllMaterials => DeliveredMaterials >= requiredMaterials;

        /// <summary>
        ///     Enabled jobs only, matching FindObjectsByType's default; inactive world tiles are excluded.
        /// </summary>
        public static IReadOnlyList<ConstructionJob> Active => ActiveList;

        /// <summary>
        ///     Looks up an enabled job by its instance id.
        /// </summary>
        public static bool TryGetActive(int instanceId, out ConstructionJob job)
        {
            return ActiveById.TryGetValue(instanceId, out job);
        }

        /// <summary>
        ///     Clears the registry so disabled domain reload cannot keep stale entries between play sessions.
        /// </summary>
        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void ResetActiveRegistry()
        {
            for (var i = 0; i < ActiveList.Count; i++)
            {
                var job = ActiveList[i];
                if (job != null) job._registryIndex = -1;
            }

            ActiveList.Clear();
            ActiveById.Clear();
        }

        private void OnEnable()
        {
            Register();
        }

        private void OnDisable()
        {
            Unregister();
        }

        public void Initialize(Blueprint blueprint)
        {
            TargetBlueprint = blueprint;
            DeliveredMaterials = 0f;
            WorkProgress = 0f;
            IsCompleted = false;

            if (TargetBlueprint) TargetBlueprint.SetState(BuildingState.Blueprint);
        }

        public void DeliverMaterials(float amount)
        {
            if (IsCompleted || amount <= 0f) return;

            DeliveredMaterials = Mathf.Min(requiredMaterials, DeliveredMaterials + amount);

            if (TargetBlueprint && DeliveredMaterials > 0f)
                TargetBlueprint.SetState(BuildingState.UnderConstruction);
        }

        public void AddWork(float amount)
        {
            if (IsCompleted || amount <= 0f || !HasAllMaterials) return;

            WorkProgress = Mathf.Min(requiredWork, WorkProgress + amount);

            if (WorkProgress >= requiredWork) CompleteConstruction();
        }

        public void TryAutoDeliverMaterials(BaseStorage storage)
        {
            if (storage == null || HasAllMaterials || TargetBlueprint == null) return;

            if (TargetBlueprint.BuildingData == null || TargetBlueprint.BuildingData.requiredMaterials == null)
            {
                // No material requirements defined — deliver immediately.
                DeliverMaterials(requiredMaterials - DeliveredMaterials);
                return;
            }

            var requirements = TargetBlueprint.BuildingData.requiredMaterials;
            var delivered = requirements
                .Where(static req => req.item != null && req.amount > 0)
                .Sum(req => TryTakeMaterialsForRequirement(storage, req));

            if (delivered > 0f) DeliverMaterials(delivered);
        }

        public void CompleteConstruction()
        {
            if (IsCompleted) return;

            IsCompleted = true;
            if (!TargetBlueprint) return;

            TargetBlueprint.MarkCompleted();

            var buildingId = TargetBlueprint.BuildingData != null
                ? TargetBlueprint.BuildingData.buildingId
                : TargetBlueprint.name;

            CoreEventBus.PublishGlobal(new BuildingCompletedEvent
            {
                BuildingId = buildingId,
                Position = TargetBlueprint.transform.position,
                BuildingObject = TargetBlueprint.gameObject
            });
        }

        private int TryTakeMaterialsForRequirement(BaseStorage storage, MaterialRequirementData requirement)
        {
            var available = storage.GetAmount(requirement.item);
            var needed = requirement.amount - Mathf.RoundToInt(DeliveredMaterials); // approximate per-item tracking
            var take = Mathf.Clamp(needed, 0, available);
            if (take <= 0) return 0;
            return storage.RemoveMaterial(requirement.item, take) ? take : 0;
        }

        private void Register()
        {
            if (_registryIndex >= 0) return;

            _registryIndex = ActiveList.Count;
            ActiveList.Add(this);
            ActiveById[GetInstanceID()] = this;
        }

        private void Unregister()
        {
            if (_registryIndex < 0) return;

            var lastIndex = ActiveList.Count - 1;

            if (_registryIndex != lastIndex)
            {
                var moved = ActiveList[lastIndex];
                ActiveList[_registryIndex] = moved;
                moved._registryIndex = _registryIndex;
            }

            ActiveList.RemoveAt(lastIndex);
            ActiveById.Remove(GetInstanceID());
            _registryIndex = -1;
        }
    }
}