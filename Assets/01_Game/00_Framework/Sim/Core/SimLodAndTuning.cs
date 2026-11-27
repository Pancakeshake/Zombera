// SimLodAndTuning.cs — Unified distance-tier fidelity policy (T0/T1/T2/T3) and Unity-ready [Serializable] GameSimTuning.
// Embeds directly inside Unity ScriptableObjects AND serializes to/from Orch Game tab JSON with a SHA-256 content hash.

using System;

namespace Zombera.Sim
{
    public enum SimVisualTier
    {
        T0_Data = 0,
        T1_Proxy = 1,
        T2_Real = 2,
        T3_InteriorLive = 3
    }

    [Serializable]
    public sealed class GameSimTuning
    {
        public float FixedTickSeconds = 0.25f;
        public float RoadWindowRadiusMeters = 340f;
        public int MaxTrafficCars = 18;
        public int MaxSidewalkPeds = 36;
        public float CarRealDistMeters = 95f;
        public float PedRealDistMeters = 55f;
        public float InteriorPeekDistMeters = 58f;
        public float ZombieSpeedMps = 2.65f;
        public float ZombieDetectRadiusMeters = 34f;
        public float ZombieBiteRadiusMeters = 2.1f;
        public float PlayerMoveSpeedMps = 4.6f;
        public int OutbreakStartDay = 2;
        public float OutbreakRampDays = 4f;
        public float TurningDelayMinSeconds = 5f;
        public float TurningDelayMaxSeconds = 30f;
        public float SquadFollowDistanceMeters = 2.5f;
        public float SquadSlotSpacingMeters = 1.4f;
        public float DoorBreachDamagePerSwing = 22f;

        public void ClampInPlace()
        {
            FixedTickSeconds = SimMath.Clamp(FixedTickSeconds, 0.05f, 1.0f);
            RoadWindowRadiusMeters = SimMath.Clamp(RoadWindowRadiusMeters, 150f, 650f);
            MaxTrafficCars = SimMath.Clamp(MaxTrafficCars, 0, 64);
            MaxSidewalkPeds = SimMath.Clamp(MaxSidewalkPeds, 0, 96);
            CarRealDistMeters = SimMath.Clamp(CarRealDistMeters, 25f, 260f);
            PedRealDistMeters = SimMath.Clamp(PedRealDistMeters, 15f, 180f);
            InteriorPeekDistMeters = SimMath.Clamp(InteriorPeekDistMeters, 20f, 140f);
            ZombieSpeedMps = SimMath.Clamp(ZombieSpeedMps, 0.5f, 8f);
            ZombieDetectRadiusMeters = SimMath.Clamp(ZombieDetectRadiusMeters, 8f, 90f);
            ZombieBiteRadiusMeters = SimMath.Clamp(ZombieBiteRadiusMeters, 0.8f, 6f);
            PlayerMoveSpeedMps = SimMath.Clamp(PlayerMoveSpeedMps, 1.5f, 14f);
            OutbreakStartDay = SimMath.Clamp(OutbreakStartDay, 1, 30);
            OutbreakRampDays = SimMath.Clamp(OutbreakRampDays, 1f, 30f);
            TurningDelayMinSeconds = SimMath.Clamp(TurningDelayMinSeconds, 1f, 120f);
            TurningDelayMaxSeconds = SimMath.Max(TurningDelayMinSeconds, SimMath.Clamp(TurningDelayMaxSeconds, 2f, 300f));
            SquadFollowDistanceMeters = SimMath.Clamp(SquadFollowDistanceMeters, 1f, 12f);
            SquadSlotSpacingMeters = SimMath.Clamp(SquadSlotSpacingMeters, 0.6f, 6f);
            DoorBreachDamagePerSwing = SimMath.Clamp(DoorBreachDamagePerSwing, 5f, 100f);
        }

        public GameSimTuning Clone()
        {
            return (GameSimTuning)MemberwiseClone();
        }
    }

    /// <summary>Shared LOD promotion/demotion rules used identically by Orch Game tab and Unity adapters.</summary>
    public static class SimLodPolicy
    {
        public static SimVisualTier ClassifyVehicle(float distanceMeters, GameSimTuning tuning)
        {
            var realDist = tuning != null ? tuning.CarRealDistMeters : 95f;
            var windowDist = tuning != null ? tuning.RoadWindowRadiusMeters : 340f;
            if (distanceMeters <= realDist) return SimVisualTier.T2_Real;
            if (distanceMeters <= windowDist) return SimVisualTier.T1_Proxy;
            return SimVisualTier.T0_Data;
        }

        public static SimVisualTier ClassifyPerson(float distanceMeters, GameSimTuning tuning)
        {
            var realDist = tuning != null ? tuning.PedRealDistMeters : 55f;
            var proxyDist = SimMath.Max(realDist * 2.8f, 160f);
            if (distanceMeters <= realDist) return SimVisualTier.T2_Real;
            if (distanceMeters <= proxyDist) return SimVisualTier.T1_Proxy;
            return SimVisualTier.T0_Data;
        }

        public static SimVisualTier ClassifyBuilding(float xzDistanceMeters, float cameraAltitudeMeters,
            bool pinned, GameSimTuning tuning)
        {
            var peekDist = tuning != null ? tuning.InteriorPeekDistMeters : 58f;
            if (pinned) return SimVisualTier.T3_InteriorLive;
            if (xzDistanceMeters <= peekDist && cameraAltitudeMeters <= peekDist * 1.25f)
                return SimVisualTier.T3_InteriorLive;
            if (xzDistanceMeters <= peekDist * 2.5f) return SimVisualTier.T2_Real;
            if (xzDistanceMeters <= 320f) return SimVisualTier.T1_Proxy;
            return SimVisualTier.T0_Data;
        }
    }
}
