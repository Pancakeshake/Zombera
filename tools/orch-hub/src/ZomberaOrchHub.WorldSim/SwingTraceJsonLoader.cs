// SwingTraceJsonLoader.cs — System.Text.Json loader for Blender-baked swing-traces.json into Zombera.Sim SwingTraceSet.
// Lives in ZomberaOrchHub.WorldSim (net10.0) so Zombera.Sim remains zero-dependency netstandard2.1.

using System;
using System.Collections.Generic;
using System.IO;
using System.Text.Json;
using Zombera.Combat.Melee.Actions;

namespace ZomberaOrchHub.WorldSim
{
    public static class SwingTraceJsonLoader
    {
        public const string DefaultRelativePath = "artifacts/orch/gamesim-assets/combat/swing-traces.json";

        public static SwingTraceSet LoadOrFallback(string filePath, bool mergeWithFallback = true)
        {
            var result = mergeWithFallback ? SwingTraceSet.CreateDefaultFallback() : new SwingTraceSet();
            if (string.IsNullOrWhiteSpace(filePath) || !File.Exists(filePath))
            {
                return result;
            }

            var json = File.ReadAllText(filePath);
            return LoadFromJson(json, mergeWithFallback);
        }

        public static SwingTraceSet LoadFromJson(string json, bool mergeWithFallback = true)
        {
            var set = mergeWithFallback ? SwingTraceSet.CreateDefaultFallback() : new SwingTraceSet();
            if (string.IsNullOrWhiteSpace(json))
            {
                return set;
            }

            using var doc = JsonDocument.Parse(json);
            if (!doc.RootElement.TryGetProperty("clips", out var clipsEl) || clipsEl.ValueKind != JsonValueKind.Object)
            {
                return set;
            }

            foreach (var prop in clipsEl.EnumerateObject())
            {
                var clip = ParseClip(prop.Name, prop.Value);
                if (clip != null)
                {
                    set.AddOrReplace(clip);
                }
            }

            return set;
        }

        private static SwingTraceClip ParseClip(string fallbackId, JsonElement el)
        {
            if (el.ValueKind != JsonValueKind.Object) return null;

            var id = GetString(el, "id", fallbackId);
            var weaponKind = ParseWeaponKind(GetString(el, "weaponKind", "Katana"));
            var direction = ParseDirection(GetString(el, "direction", "None"));
            var samples = ParseSamples(el, "samples");
            var femaleSamples = ParseSamples(el, "femaleSamples");

            return new SwingTraceClip
            {
                ClipName = id,
                Pack = GetString(el, "pack", ""),
                Category = GetString(el, "category", "attack"),
                WeaponKind = weaponKind,
                Direction = direction,
                Loop = GetBool(el, "loop", false),
                Duration = GetFloat(el, "duration", 0.75f),
                ReleaseStart = GetFloat(el, "releaseStart", 0.28f),
                ReleaseEnd = GetFloat(el, "releaseEnd", 0.66f),
                PeakHandSpeed = GetFloat(el, "peakHandSpeed", 4.5f),
                ReachM = GetFloat(el, "reachM", 1.4f),
                RootLungeZ = GetFloat(el, "rootLungeZ", 0f),
                UprightOk = GetBool(el, "uprightOk", true),
                Samples = samples,
                FemaleSamples = femaleSamples.Length > 0 ? femaleSamples : null
            };
        }

        private static SwingTraceSample[] ParseSamples(JsonElement el, string propName)
        {
            if (!el.TryGetProperty(propName, out var arr) || arr.ValueKind != JsonValueKind.Array)
            {
                return Array.Empty<SwingTraceSample>();
            }

            var list = new List<SwingTraceSample>(arr.GetArrayLength());
            foreach (var item in arr.EnumerateArray())
            {
                if (item.ValueKind != JsonValueKind.Object) continue;
                list.Add(new SwingTraceSample(
                    GetFloat(item, "t", 0f),
                    GetFloat(item, "bx", 0f),
                    GetFloat(item, "by", 1.15f),
                    GetFloat(item, "bz", 0.35f),
                    GetFloat(item, "tx", 0f),
                    GetFloat(item, "ty", 1.15f),
                    GetFloat(item, "tz", 1.25f),
                    GetFloat(item, "rx", 0f),
                    GetFloat(item, "rz", 0f)));
            }

            return list.ToArray();
        }

        private static CombatWeaponKind ParseWeaponKind(string raw)
        {
            return Enum.TryParse<CombatWeaponKind>(raw, true, out var parsed)
                ? parsed
                : CombatWeaponKind.Katana;
        }

        private static SwingDirection ParseDirection(string raw)
        {
            return Enum.TryParse<SwingDirection>(raw, true, out var parsed)
                ? parsed
                : SwingDirection.None;
        }

        private static string GetString(JsonElement el, string name, string fallback)
        {
            return el.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.String
                ? (v.GetString() ?? fallback)
                : fallback;
        }

        private static bool GetBool(JsonElement el, string name, bool fallback)
        {
            if (!el.TryGetProperty(name, out var v)) return fallback;
            if (v.ValueKind == JsonValueKind.True) return true;
            if (v.ValueKind == JsonValueKind.False) return false;
            return fallback;
        }

        private static float GetFloat(JsonElement el, string name, float fallback)
        {
            return el.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.Number && v.TryGetSingle(out var f)
                ? f
                : fallback;
        }
    }
}
