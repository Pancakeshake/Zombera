using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;
using Zombera.Inventory;

namespace Zombera.Tests.Inventory
{
    /// <summary>
    /// Tiny pure-C# JSON writer/reader for the save tests. JsonUtility is unavailable in the
    /// offline test project and System.Text.Json is not guaranteed in the Unity test assembly, so
    /// the test project carries this minimal implementation (tests only, never Core).
    /// </summary>
    internal static partial class SaveJson
    {
        public static string Write(InventorySaveDataV2 data)
        {
            var builder = new StringBuilder();
            builder.Append("{\n");
            builder.Append("  \"version\": ").Append(data.version).Append(",\n");
            builder.Append("  \"nextInstanceId\": ").Append(data.nextInstanceId).Append(",\n");
            AppendUnits(builder, data.units);
            AppendContainers(builder, data.containers);
            builder.Append("}\n");
            return builder.ToString();
        }

        public static object Parse(string text)
        {
            return new JsonParser(text).ParseDocument();
        }

        public static Dictionary<string, object> AsObject(object value)
        {
            return value as Dictionary<string, object>;
        }

        public static List<object> AsArray(object value)
        {
            return value as List<object>;
        }

        public static object Get(Dictionary<string, object> data, string key)
        {
            if (data == null || !data.TryGetValue(key, out var value))
            {
                return null;
            }

            return value;
        }

        public static string AsString(object value)
        {
            return value as string ?? string.Empty;
        }

        public static int AsInt(object value)
        {
            return value is double number ? (int)number : 0;
        }

        public static float AsFloat(object value)
        {
            return value is double number ? (float)number : 0f;
        }

        public static bool AsBool(object value)
        {
            return value is bool flag && flag;
        }

        private static void AppendUnits(StringBuilder builder, UnitInventorySaveData[] units)
        {
            builder.Append("  \"units\": [");
            if (units == null || units.Length == 0)
            {
                builder.Append("],\n");
                return;
            }

            builder.Append('\n');
            for (var i = 0; i < units.Length; i++)
            {
                AppendUnit(builder, units[i]);
                builder.Append(i < units.Length - 1 ? ",\n" : "\n");
            }

            builder.Append("  ],\n");
        }

        private static void AppendUnit(StringBuilder builder, UnitInventorySaveData unit)
        {
            builder.Append("    {\n");
            builder.Append("      \"unitSaveId\": ");
            AppendString(builder, unit.unitSaveId);
            builder.Append(",\n");
            AppendItemArray(builder, "      ", "bag", unit.bag, true);
            AppendEquipped(builder, unit.equipped);
            builder.Append("      \"activeSlot\": ").Append(unit.activeSlot).Append('\n');
            builder.Append("    }");
        }

        private static void AppendEquipped(StringBuilder builder, EquippedSaveData[] equipped)
        {
            builder.Append("      \"equipped\": [");
            if (equipped == null || equipped.Length == 0)
            {
                builder.Append("],\n");
                return;
            }

            builder.Append('\n');
            for (var i = 0; i < equipped.Length; i++)
            {
                AppendEquippedEntry(builder, equipped[i], i == equipped.Length - 1);
            }

            builder.Append("      ],\n");
        }

        private static void AppendEquippedEntry(
            StringBuilder builder,
            EquippedSaveData entry,
            bool last)
        {
            if (entry == null)
            {
                builder.Append(last ? "        null\n" : "        null,\n");
                return;
            }

            builder.Append("        { \"slot\": ").Append(entry.slot).Append(", \"item\": ");
            AppendItem(builder, entry.item);
            builder.Append(last ? " }\n" : " },\n");
        }

        private static void AppendContainers(StringBuilder builder, ContainerSaveData[] containers)
        {
            builder.Append("  \"containers\": [");
            if (containers == null || containers.Length == 0)
            {
                builder.Append("]\n");
                return;
            }

            builder.Append('\n');
            for (var i = 0; i < containers.Length; i++)
            {
                AppendContainer(builder, containers[i]);
                builder.Append(i < containers.Length - 1 ? ",\n" : "\n");
            }

            builder.Append("  ]\n");
        }

        private static void AppendContainer(StringBuilder builder, ContainerSaveData container)
        {
            builder.Append("    {\n");
            builder.Append("      \"containerId\": ");
            AppendString(builder, container.containerId);
            builder.Append(",\n");
            builder.Append("      \"kind\": ").Append(container.kind).Append(",\n");
            builder.Append("      \"ownerKind\": ").Append(container.ownerKind).Append(",\n");
            builder.Append("      \"ownerKey\": ");
            AppendString(builder, container.ownerKey);
            builder.Append(",\n");
            builder.Append("      \"ownerPersonId\": ").Append(container.ownerPersonId).Append(",\n");
            builder.Append("      \"x\": ").Append(Float(container.x)).Append(",\n");
            builder.Append("      \"y\": ").Append(Float(container.y)).Append(",\n");
            builder.Append("      \"z\": ").Append(Float(container.z)).Append(",\n");
            builder.Append("      \"baseId\": ").Append(container.baseId).Append(",\n");
            builder.Append("      \"hasGeneration\": ").Append(container.hasGeneration ? "true" : "false").Append(",\n");
            builder.Append("      \"generationSeed\": ").Append(container.generationSeed).Append(",\n");
            builder.Append("      \"generationStage\": ").Append(container.generationStage).Append(",\n");
            builder.Append("      \"generationWealthTier\": ").Append(container.generationWealthTier).Append(",\n");
            builder.Append("      \"generationTableId\": ");
            AppendString(builder, container.generationTableId);
            builder.Append(",\n");
            builder.Append("      \"generationTableVersion\": ").Append(container.generationTableVersion).Append(",\n");
            AppendItemArray(builder, "      ", "items", container.items, false);
            builder.Append("    }");
        }

        private static void AppendItemArray(
            StringBuilder builder,
            string indent,
            string name,
            ItemInstanceSaveDataV2[] items,
            bool trailingComma)
        {
            builder.Append(indent).Append('"').Append(name).Append("\": [");
            if (items == null || items.Length == 0)
            {
                builder.Append(']');
                if (trailingComma)
                {
                    builder.Append(',');
                }

                builder.Append('\n');
                return;
            }

            builder.Append('\n');
            for (var i = 0; i < items.Length; i++)
            {
                builder.Append(indent).Append("  ");
                AppendItem(builder, items[i]);
                builder.Append(i < items.Length - 1 ? ",\n" : "\n");
            }

            builder.Append(indent).Append(']');
            if (trailingComma)
            {
                builder.Append(',');
            }

            builder.Append('\n');
        }

        private static void AppendItem(StringBuilder builder, ItemInstanceSaveDataV2 item)
        {
            if (item == null)
            {
                builder.Append("null");
                return;
            }

            builder.Append("{ \"id\": ").Append(item.id);
            builder.Append(", \"defId\": ");
            AppendString(builder, item.defId);
            builder.Append(", \"qty\": ").Append(item.qty);
            builder.Append(", \"quality\": ").Append(item.quality);
            builder.Append(", \"condition\": ").Append(Float(item.condition));
            builder.Append(", \"maxCondition\": ").Append(Float(item.maxCondition));
            builder.Append(", \"loadedRounds\": ").Append(item.loadedRounds);
            builder.Append(", \"stolenFrom\": ").Append(item.stolenFrom);
            builder.Append(", \"flags\": ").Append(item.flags);
            builder.Append(" }");
        }

        private static string Float(float value)
        {
            return value.ToString("R", CultureInfo.InvariantCulture);
        }

        private static void AppendString(StringBuilder builder, string value)
        {
            builder.Append('"');
            var text = value ?? string.Empty;
            for (var i = 0; i < text.Length; i++)
            {
                AppendChar(builder, text[i]);
            }

            builder.Append('"');
        }

        private static void AppendChar(StringBuilder builder, char c)
        {
            switch (c)
            {
                case '"':
                    builder.Append("\\\"");
                    return;
                case '\\':
                    builder.Append("\\\\");
                    return;
                case '\n':
                    builder.Append("\\n");
                    return;
                case '\r':
                    builder.Append("\\r");
                    return;
                case '\t':
                    builder.Append("\\t");
                    return;
                default:
                    if (c < ' ')
                    {
                        builder.Append("\\u").Append(((int)c).ToString("X4", CultureInfo.InvariantCulture));
                        return;
                    }

                    builder.Append(c);
                    return;
            }
        }

    }
}
