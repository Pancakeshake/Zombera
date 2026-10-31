using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Reflection;
using UnityEngine;
using Zombera.Characters;
using Zombera.Core;
using Zombera.Core.Population;
using Zombera.Systems;

namespace Zombera.DayOneDump
{
    internal static class Program
    {
        private static void Main(string[] args)
        {
            if (args.Length > 0 && args[0] == "--roll")
            {
                Console.WriteLine(RollHash().ToString(CultureInfo.InvariantCulture));
                return;
            }

            var fixtureDir = args.Length > 0 ? args[0] : "fixtures";
            var files = Directory.GetFiles(fixtureDir, "*.json");
            Array.Sort(files, StringComparer.Ordinal);

            var apply = typeof(PlayerSaveProvider).GetMethod(
                "ApplyUnitStatsSaveData", BindingFlags.NonPublic | BindingFlags.Static);
            if (apply == null) throw new InvalidOperationException("ApplyUnitStatsSaveData not found.");

            foreach (var path in files)
            {
                var name = Path.GetFileNameWithoutExtension(path);
                var data = JsonUtility.FromJson<UnitStatsSaveData>(File.ReadAllText(path));
                var gameObject = new GameObject("dayone-" + name);
                var stats = gameObject.AddComponent<UnitStats>();
                apply.Invoke(null, new object[] { stats, data });

                PrintStats(name, stats);
                PrintEffects(name, stats);
            }
        }

        private static void PrintStats(string fixture, UnitStats stats)
        {
            var keys = UnitStatCatalog.TrainableStatKeys;
            for (var i = 0; i < keys.Length; i++)
            {
                var key = keys[i];
                Console.WriteLine(string.Format(
                    CultureInfo.InvariantCulture,
                    "{0}|stat|{1}|level={2}|xp={3:0.####}|value={4}|next={5:0.####}",
                    fixture, key, stats.GetStatLevel(key), stats.GetStatExperience(key),
                    stats.GetStatValue(key), stats.GetStatExperienceRequiredForNextLevel(key)));
            }
        }

        private static void PrintEffects(string fixture, UnitStats stats)
        {
            var methods = new List<MethodInfo>();
            foreach (var method in typeof(UnitStats).GetMethods(BindingFlags.Public | BindingFlags.Instance))
            {
                if (!IsRequestedEffect(method)) continue;
                methods.Add(method);
            }

            methods.Sort((a, b) => string.CompareOrdinal(a.Name, b.Name));
            for (var i = 0; i < methods.Count; i++)
            {
                var method = methods[i];
                var parameters = method.GetParameters();
                var value = parameters.Length == 0
                    ? method.Invoke(stats, null)
                    : method.Invoke(stats, new object[] { 100f });
                Console.WriteLine(string.Format(
                    CultureInfo.InvariantCulture,
                    "{0}|effect|{1}={2:0.######}",
                    fixture, method.Name, Convert.ToSingle(value, CultureInfo.InvariantCulture)));
            }
        }

        private static bool IsRequestedEffect(MethodInfo method)
        {
            var name = method.Name;
            var parameters = method.GetParameters();

            if (parameters.Length == 0 &&
                name.StartsWith("Get", StringComparison.Ordinal) &&
                (name.Contains("Multiplier") || name.Contains("Chance")))
                return true;

            return parameters.Length == 1 &&
                   parameters[0].ParameterType == typeof(float) &&
                   name.StartsWith("Apply", StringComparison.Ordinal) &&
                   name.EndsWith("Scaling", StringComparison.Ordinal);
        }

        private static ulong RollHash()
        {
            var hash = 14695981039346656037UL;
            var seeds = new[] { 1, 7, 42 };
            for (var s = 0; s < seeds.Length; s++)
            {
                for (var person = 0; person < 5000; person++)
                {
                    var block = PersonSkills.Roll(person, seeds[s]);
                    for (var key = 0; key <= 23; key++)
                    {
                        hash = Fnv1a(hash, (byte)key);
                        hash = Fnv1a(hash, (byte)block[key]);
                    }
                }
            }

            return hash;
        }

        private static ulong Fnv1a(ulong hash, byte value)
        {
            hash ^= value;
            return hash * 1099511628211UL;
        }
    }
}
