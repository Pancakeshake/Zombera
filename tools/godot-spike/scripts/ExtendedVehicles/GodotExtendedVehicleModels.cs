// GodotExtendedVehicleModels.cs — Milestone G58 data catalog for extended bought vehicles,
// emergency response fleet (Police, Ambulance, Fire), and military armor: helicopter, motorcycle,
// towable trailers, tram, construction truck, police interceptor, ambulance, fire truck, tank/APC,
// and wrecked highway roadblocks. Pure data + static math; headless-safe, no Godot nodes.
using System;
using System.Collections.Generic;

namespace Zombera.GodotSpike
{
    public enum ExtendedVehicleKind
    {
        Helicopter,
        Motorcycle,
        Trailer,
        Tram,
        ConstructionTruck,
        PoliceInterceptor,
        Tank,
        WreckedRoadblock,
        Ambulance,
        FireTruck
    }

    // One extended vehicle archetype referencing a real .glb/.fbx bought-asset source.
    public sealed class ExtendedVehicleArchetype
    {
        public ExtendedVehicleKind Kind;
        public string Id = "";
        public string SourceModel = "";   // .glb/.fbx under BoughtAssets (Helicopter1 pairs with G42 helicopterplatform.glb)
        public float MassKg;
        public float MaxSpeedMps;
        public float ArmorFactor = 1f;     // small-arms damage multiplier (0.15 = heavy armor)
        public float CargoKg;              // towable/haul capacity
        public EmergencyServiceKind EmergencyService = EmergencyServiceKind.None;
    }

    public static class ExtendedVehicleCatalog
    {
        public static IReadOnlyList<ExtendedVehicleArchetype> Archetypes => _all;

        private static readonly List<ExtendedVehicleArchetype> _all = new()
        {
            new() { Kind = ExtendedVehicleKind.Helicopter,       Id = "Helicopter1",       SourceModel = "Helicopter1.glb",       MassKg = 2200f,  MaxSpeedMps = 70f },
            new() { Kind = ExtendedVehicleKind.Motorcycle,       Id = "Harley",            SourceModel = "Harley.glb",            MassKg = 300f,   MaxSpeedMps = 45f },
            new() { Kind = ExtendedVehicleKind.Trailer,          Id = "TrailerURP",        SourceModel = "TrailerURP.glb",        MassKg = 900f,                    CargoKg = 600f },
            new() { Kind = ExtendedVehicleKind.Tram,             Id = "Tram",              SourceModel = "Tram.glb",              MassKg = 15000f, MaxSpeedMps = 14f },
            new() { Kind = ExtendedVehicleKind.ConstructionTruck,Id = "ConstructionTruck", SourceModel = "ConstructionTruck.glb", MassKg = 8000f,  MaxSpeedMps = 22f, CargoKg = 3000f },
            new() { Kind = ExtendedVehicleKind.PoliceInterceptor,Id = "PoliceInterceptor", SourceModel = "PoliceInterceptor.glb", MassKg = 1800f,  MaxSpeedMps = 58f, EmergencyService = EmergencyServiceKind.Police },
            new() { Kind = ExtendedVehicleKind.Tank,             Id = "MilitaryAPC",       SourceModel = "Tank.glb",              MassKg = 42000f, MaxSpeedMps = 18f, ArmorFactor = 0.15f },
            new() { Kind = ExtendedVehicleKind.WreckedRoadblock, Id = "WreckedRoadblock",  SourceModel = "WreckedRoadblock.glb",  MassKg = 1400f },
            new() { Kind = ExtendedVehicleKind.Ambulance,        Id = "Ambulance",         SourceModel = "Ambulance.glb",         MassKg = 3400f,  MaxSpeedMps = 36f, CargoKg = 450f, EmergencyService = EmergencyServiceKind.Ambulance },
            new() { Kind = ExtendedVehicleKind.FireTruck,        Id = "FireTruck",         SourceModel = "FireTruck.glb",         MassKg = 14500f, MaxSpeedMps = 28f, CargoKg = 2200f, ArmorFactor = 0.72f, EmergencyService = EmergencyServiceKind.Fire },
        };

        public static ExtendedVehicleArchetype Get(ExtendedVehicleKind k)
        {
            for (int i = 0; i < _all.Count; i++)
                if (_all[i].Kind == k) return _all[i];
            return null;
        }

        // Deterministic highway wreck barricade sites (salvageable via G52). Zero RNG, staggered angles.
        public static IReadOnlyList<(float X, float Z, float Yaw)> RoadblockSites(int count, float spacing = 22f)
        {
            var list = new List<(float, float, float)>(count);
            for (int i = 0; i < count; i++)
            {
                float z = -spacing * count * 0.5f + i * spacing;
                float yaw = (i % 2 == 0) ? 0.35f : -0.35f;
                list.Add((6f + (i % 3) * 1.5f, z, yaw));
            }
            return list;
        }

        public static class VehicleMath
        {
            // Motorcycle counter-steer lean (deg): proportional to speed * turn rate, clamped ±38°.
            public static float LeanDegrees(float speedMps, float turnRateRadPerSec)
                => Math.Clamp(speedMps * turnRateRadPerSec * 5f, -38f, 38f);

            // Heavy-armor-reduced small-arms damage (0.15× on a Tank/APC).
            public static float ArmoredDamage(float raw, float armorFactor) => raw * armorFactor;
        }
    }
}
