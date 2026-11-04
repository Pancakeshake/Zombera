// Reads the live city-houses census and maps each archetype prefix to an NpcHouseKind.
using System;
using System.Collections.Generic;
using System.IO;
using Zombera.Social;

namespace Zombera.NpcDialogueLab.Lab.Data
{
    public sealed class HouseRow
    {
        public int Index;
        public string SettlementId = string.Empty;
        public double DoorX;
        public double DoorZ;
        public int Storeys;
        public string Archetype = string.Empty;
        public NpcHouseKind Kind;
    }

    public static class CityHouses
    {
        /// <summary>Documented prefix -> kind mapping (report.md repeats it).</summary>
        public const string MappingNote =
            "residential->Residential, apartment->Apartment, commercial->Commercial, industrial->Industrial, " +
            "citycore->CityCore, civic|hospital|school|police|fire|church->Civic, anything else->Other";

        public static List<HouseRow> Load(string path)
        {
            if (!File.Exists(path))
            {
                throw new FileNotFoundException("city-houses.json not found.", path);
            }

            SocialJsonValue root = SocialJson.Parse(File.ReadAllText(path));
            SocialJsonValue houses = root.Get("houses");
            if (houses == null || houses.Kind != SocialJsonKind.Array)
            {
                throw new FormatException("city-houses.json has no houses[] array.");
            }

            var rows = new List<HouseRow>(houses.Count);
            for (int i = 0; i < houses.Count; i++)
            {
                rows.Add(ParseHouse(houses[i], i));
            }

            return rows;
        }

        /// <summary>First settlement centre, used as the fixed point for the nearest-200 pool.</summary>
        public static double[] ReadFirstSettlementCenter(string path, out string settlementName)
        {
            settlementName = "unknown";
            SocialJsonValue root = SocialJson.Parse(File.ReadAllText(path));
            SocialJsonValue settlements = root.Get("settlements");
            if (settlements == null || settlements.Kind != SocialJsonKind.Array || settlements.Count == 0)
            {
                return new[] { 0.0, 0.0 };
            }

            SocialJsonValue first = settlements[0];
            settlementName = first.GetString("name", "unknown");
            SocialJsonValue center = first.Get("centerXZ");
            if (center == null || center.Kind != SocialJsonKind.Array || center.Count < 2)
            {
                return new[] { 0.0, 0.0 };
            }

            return new[] { (double)center[0].AsFloat(0f), (double)center[1].AsFloat(0f) };
        }

        public static NpcHouseKind KindFor(string archetype)
        {
            string prefix = PrefixOf(archetype).ToLowerInvariant();
            switch (prefix)
            {
                case "residential":
                    return NpcHouseKind.Residential;
                case "apartment":
                case "apartments":
                    return NpcHouseKind.Apartment;
                case "commercial":
                    return NpcHouseKind.Commercial;
                case "industrial":
                    return NpcHouseKind.Industrial;
                case "citycore":
                    return NpcHouseKind.CityCore;
                case "civic":
                case "hospital":
                case "school":
                case "police":
                case "fire":
                case "church":
                    return NpcHouseKind.Civic;
                default:
                    return NpcHouseKind.Other;
            }
        }

        public static string PrefixOf(string archetype)
        {
            if (string.IsNullOrEmpty(archetype))
            {
                return "unknown";
            }

            int underscore = archetype.IndexOf('_');
            return underscore < 0 ? archetype : archetype.Substring(0, underscore);
        }

        private static HouseRow ParseHouse(SocialJsonValue node, int index)
        {
            var row = new HouseRow
            {
                Index = index,
                SettlementId = node.GetString("settlementId", string.Empty),
                Storeys = node.GetInt("storeys", 1),
                Archetype = node.GetString("archetype", string.Empty)
            };

            double posX;
            double posZ;
            ReadPoint(node.Get("posXZ"), out posX, out posZ);
            if (!ReadPoint(node.Get("doorXZ"), out row.DoorX, out row.DoorZ))
            {
                row.DoorX = posX;
                row.DoorZ = posZ;
            }

            row.Kind = KindFor(row.Archetype);
            return row;
        }

        private static bool ReadPoint(SocialJsonValue node, out double x, out double z)
        {
            x = 0.0;
            z = 0.0;
            if (node == null || node.Kind != SocialJsonKind.Array || node.Count < 2)
            {
                return false;
            }

            x = node[0].AsFloat(0f);
            z = node[1].AsFloat(0f);
            return true;
        }
    }
}
