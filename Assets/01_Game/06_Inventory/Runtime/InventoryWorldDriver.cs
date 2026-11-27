using UnityEngine;
using Zombera.Core;
using Zombera.Interaction;

namespace Zombera.Inventory
{
    /// <summary>
    /// The single runtime driver for <see cref="InventoryWorld" />. Created once after the first
    /// scene load, persists across scenes, ticks only in world states, and resets on the world ->
    /// MainMenu edge. Idempotent and free of per-frame allocations.
    /// </summary>
    [DisallowMultipleComponent]
    public sealed class InventoryWorldDriver : MonoBehaviour
    {
        private const string ObjectName = "[InventoryWorld]";

        private static InventoryWorldDriver _instance;
        private GameState _lastState = GameState.Booting;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        private static void Boot()
        {
            // One authored loot source, installed once. Idempotent: a second Boot cannot reinstall or
            // re-log, and a failed load leaves the world on its empty table set instead of throwing.
            InventoryLootData.EnsureInstalled();
            if (_instance != null)
            {
                return;
            }

            var host = new GameObject(ObjectName);
            DontDestroyOnLoad(host);
            _instance = host.AddComponent<InventoryWorldDriver>();
            Debug.Log("[InventoryWorldDriver] Created " + ObjectName + ".");
        }

        private void Update()
        {
            var state = GameManagerGateway.HasInstance
                ? GameManagerGateway.Instance.CurrentState
                : GameState.Booting;
            if (IsWorldState(state))
            {
                InventoryWorld.Tick(Time.deltaTime);
            }
            else if (state == GameState.MainMenu && _lastState != GameState.MainMenu)
            {
                InventoryWorld.Reset();
            }

            _lastState = state;
        }

        private void OnEnable()
        {
            ContainerSearchCompletion.EnsureHooked();
            ContainerInteractionProvider.EnsureRegistered();
            InteractionTargetRegistry.Register(ClutterInteractionProvider.Instance);
        }

        private void OnDestroy()
        {
            ContainerInteractionProvider.Unregister();
            InteractionTargetRegistry.Unregister(ClutterInteractionProvider.Instance);
            if (_instance == this)
            {
                _instance = null;
            }
        }

        private static bool IsWorldState(GameState state)
        {
            return state == GameState.LoadingWorld ||
                   state == GameState.Playing ||
                   state == GameState.Paused;
        }
    }
}
