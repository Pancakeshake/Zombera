// Pure sink-to-tap rule: a sink by name or the Washing role, minus prop families that are not sinks.
using System;
using Zombera.Props;

namespace Zombera.Needs
{
    public static class SinkTapTable
    {
        // Prop families that live beside sinks but must never receive a tap. The names are the real
        // kitchen and bathroom prefab families; the table is deliberately narrow.
        private static readonly string[] NonSinkPrefixes =
        {
            "BathTub",
            "ShowerSystem",
            "Toilet",
            "TowelHanger",
            "TissueHanger",
            "KitchenExhaust",
            "KitchenOven",
            "MicrowaveOven",
            "Refrigerator",
            "GasStove"
        };

        /// <summary>
        ///     True when a prop should carry a tap: its name contains "sink" case-insensitively, or its
        ///     baked role is <see cref="HousePropRole.Washing" />. Known non-sink families are excluded.
        /// </summary>
        public static bool ShouldTap(string propName, HousePropRole role)
        {
            var name = Normalise(propName);
            if (IsKnownNonSink(name))
            {
                return false;
            }

            if (role == HousePropRole.Washing)
            {
                return true;
            }

            return name.IndexOf("sink", StringComparison.OrdinalIgnoreCase) >= 0;
        }

        private static string Normalise(string propName)
        {
            if (string.IsNullOrEmpty(propName))
            {
                return string.Empty;
            }

            const string cloneSuffix = "(Clone)";
            return propName.EndsWith(cloneSuffix, StringComparison.OrdinalIgnoreCase)
                ? propName.Substring(0, propName.Length - cloneSuffix.Length).Trim()
                : propName;
        }

        private static bool IsKnownNonSink(string name)
        {
            if (name.Length == 0)
            {
                return false;
            }

            for (var i = 0; i < NonSinkPrefixes.Length; i++)
            {
                if (name.StartsWith(NonSinkPrefixes[i], StringComparison.OrdinalIgnoreCase))
                {
                    return true;
                }
            }

            return false;
        }
    }
}
