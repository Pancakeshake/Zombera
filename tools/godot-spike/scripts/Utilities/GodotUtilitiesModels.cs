using Godot;

namespace Zombera.GodotSpike
{
    // G38 power-grid & farming data model. Self-contained: no Tier-1 Power/Farming types exist yet.
    public enum PowerNodeKind { Generator, SolarPanel, BatteryBank, Floodlight, Fridge, Workbench }
    public enum CropKind { Wheat, Potatoes, Tomatoes, Herbs }
    public enum CropStage { Seed, Sprout, Growing, Mature, Withered }

    public sealed class PowerNode
    {
        public PowerNodeKind Kind;
        public Vector3 Pos;
        public float Fuel;      // 0..100 L (generators)
        public float Capacity;  // kW rating
        public float Output;    // current kW
        public bool Powered;
    }

    public sealed class PowerWire { public int From; public int To; }

    public sealed class CropPlot
    {
        public CropKind Kind;
        public Vector3 Pos;
        public CropStage Stage;
        public float Growth;     // 0..1
        public float Hydration;  // 0..1
    }

    public sealed class UtilityState
    {
        public const int PowerShutoffDay = 14;
        public const int WaterShutoffDay = 10;
        public bool PowerGridActive = true;
        public bool WaterGridActive = true;
    }

    // Sim tuning + visual palette, kept out of the system class so it stays < 440L.
    public static class UtilitiesTuning
    {
        public const float GeneratorBurnPerHour = 2.0f;   // L/h under load
        public const float CropGrowthPerHour = 0.04f;     // ~25 hydrated hours to mature
        public const float HydrationDrainPerHour = 0.03f;

        public static CropStage StageFor(float growth, float hydration)
        {
            if (hydration <= 0f && growth < 1f) return CropStage.Withered;
            if (growth >= 1f) return CropStage.Mature;
            if (growth >= 0.6f) return CropStage.Growing;
            if (growth >= 0.25f) return CropStage.Sprout;
            return CropStage.Seed;
        }

        // Day/night sun curve * weather, 0 at night.
        public static float SolarFactor(float simHours, WeatherPreset weather)
        {
            float day = Mathf.Max(0f, Mathf.Sin((simHours - 6f) / 12f * Mathf.Pi));
            float w = weather == WeatherPreset.Storm ? 0.15f
                    : weather == WeatherPreset.Overcast ? 0.4f : 1f;
            return day * w;
        }

        public static int HarvestYield(CropPlot c) => c.Stage != CropStage.Mature ? 0 : c.Kind switch
        {
            CropKind.Wheat => 6,
            CropKind.Potatoes => 5,
            CropKind.Tomatoes => 4,
            _ => 3, // herbs
        };

        public static Color PowerColor(PowerNodeKind k) => k switch
        {
            PowerNodeKind.Generator => new Color(0.55f, 0.5f, 0.2f),
            PowerNodeKind.SolarPanel => new Color(0.1f, 0.2f, 0.45f),
            PowerNodeKind.BatteryBank => new Color(0.2f, 0.45f, 0.2f),
            PowerNodeKind.Floodlight => new Color(0.9f, 0.85f, 0.6f),
            PowerNodeKind.Fridge => new Color(0.7f, 0.75f, 0.8f),
            _ => new Color(0.5f, 0.45f, 0.4f), // workbench
        };

        public static Color CropColor(CropStage s) => s switch
        {
            CropStage.Seed => new Color(0.35f, 0.25f, 0.15f),
            CropStage.Sprout => new Color(0.4f, 0.6f, 0.25f),
            CropStage.Growing => new Color(0.25f, 0.55f, 0.2f),
            CropStage.Mature => new Color(0.75f, 0.7f, 0.25f),
            _ => new Color(0.35f, 0.3f, 0.2f), // withered
        };
    }
}
