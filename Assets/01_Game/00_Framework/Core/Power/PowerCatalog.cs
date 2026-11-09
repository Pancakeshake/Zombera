// Static starting-value catalogue for power pieces, looked up by ordinal id.
namespace Zombera.Power
{
    using System;

    public static class PowerCatalog
    {
        private static readonly PowerSourceDef[] Sources =
        {
            new PowerSourceDef(PowerPieceIds.Generator, 2000f, 12f),
            new PowerSourceDef(PowerPieceIds.GeneratorLarge, 6000f, 12f)
        };

        private static readonly PowerLoadDef[] Loads =
        {
            new PowerLoadDef(PowerPieceIds.WaterPump, 800f, 0),
            new PowerLoadDef(PowerPieceIds.Floodlight, 500f, 1),
            new PowerLoadDef(PowerPieceIds.Lamp, 60f, 2)
        };

        public static bool TryGetSource(string id, out PowerSourceDef def)
        {
            for (int i = 0; i < Sources.Length; i++)
            {
                if (string.Equals(Sources[i].Id, id, StringComparison.Ordinal))
                {
                    def = Sources[i];
                    return true;
                }
            }

            def = null;
            return false;
        }

        public static bool TryGetLoad(string id, out PowerLoadDef def)
        {
            for (int i = 0; i < Loads.Length; i++)
            {
                if (string.Equals(Loads[i].Id, id, StringComparison.Ordinal))
                {
                    def = Loads[i];
                    return true;
                }
            }

            def = null;
            return false;
        }
    }
}
