#if UNITY_EDITOR || DEVELOPMENT_BUILD
using Zombera.AI.Turning;
using Zombera.Core;

namespace Zombera.Vfx.Bridges
{
    public sealed partial class VfxGameplayBridge
    {
        private int _devOrdersPlayed;
        private int _devGorePushes;
        private int _devDirectorEnsuredCount;

        public static VfxGameplayBridge DevInstance => _instance;

        /// <summary>True once the bridge has subscribed to the global bus (and until OnDisable).</summary>
        public static bool DevBusSubscribed => _instance != null && _instance._busSubscribed;

        public static int DevOrdersPlayed => _instance != null ? _instance._devOrdersPlayed : 0;

        public static int DevFliesLive => _instance != null && _instance._flies != null
            ? _instance._flies.LiveCount
            : 0;

        public static int DevGorePushes => _instance != null ? _instance._devGorePushes : 0;

        /// <summary>How many false-to-true gameplay transitions ran the world-entry director call.</summary>
        public static int DevDirectorEnsuredCount => _instance != null ? _instance._devDirectorEnsuredCount : 0;

        /// <summary>Runs the 4 Hz gameplay body on a caller-supplied clock.</summary>
        public static bool DevTick(float now)
        {
            var bridge = _instance;
            if (bridge == null) return false;
            bridge.TickGameplay(now);
            return true;
        }

        /// <summary>Feeds the same private handler the bus subscription uses, without publishing globally.</summary>
        public static void DevHandleSquadCommand(SquadCommandIssuedEvent gameEvent)
        {
            var bridge = _instance;
            if (bridge != null) bridge.OnSquadCommand(gameEvent);
        }

        /// <summary>Feeds the same private handler the bus subscription uses, without publishing globally.</summary>
        public static void DevHandleUnitDeath(UnitDeathEvent gameEvent)
        {
            var bridge = _instance;
            if (bridge != null) bridge.OnUnitDeath(gameEvent);
        }

        /// <summary>Feeds the same private handler the bus subscription uses, without publishing globally.</summary>
        public static void DevHandleUnitTurned(UnitTurnedEvent gameEvent)
        {
            var bridge = _instance;
            if (bridge != null) bridge.OnUnitTurned(gameEvent);
        }

        /// <summary>Stops every fly and clears the schedule, leaving the director's long-lived count as it was.</summary>
        public static void DevClear()
        {
            var bridge = _instance;
            if (bridge != null) bridge.ClearFlies();
        }

        /// <summary>The first live fly handle, so a probe can ask the service whether the effect is visible.</summary>
        public static bool DevTryGetFliesHandle(out VfxHandle handle)
        {
            handle = default;
            var bridge = _instance;
            if (bridge == null || bridge._flyCount <= 0) return false;
            handle = bridge._flyHandles[0];
            return handle.IsValid;
        }
    }
}
#endif
