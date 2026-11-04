using System;
using System.Text;
using Zombera.Vfx;
using Zombera.Vfx.Runtime;

namespace Zombera.Vfx.Editor
{
    /// <summary>One materialised provider row: every value the builder needs, with no Unity object reference.</summary>
    public readonly struct VefectsExplosionPlanRow
    {
        public VefectsExplosionPlanRow(
            string keyId,
            string name,
            string definitionPath,
            string nearPath,
            string nearGuid,
            string midPath,
            string inHouseFallbackKey,
            VfxCategory category,
            OverdrawClass overdraw,
            int prewarm,
            int max,
            bool midStripped,
            bool largeNearCap,
            float lightSeconds,
            bool longLived)
        {
            KeyId = keyId;
            Name = name;
            DefinitionPath = definitionPath;
            NearPath = nearPath;
            NearGuid = nearGuid;
            MidPath = midPath;
            InHouseFallbackKey = inHouseFallbackKey;
            Category = category;
            Overdraw = overdraw;
            Prewarm = prewarm;
            Max = max;
            MidStripped = midStripped;
            LargeNearCap = largeNearCap;
            LightSeconds = lightSeconds;
            LongLived = longLived;
        }

        public string KeyId { get; }

        public string Name { get; }

        public string DefinitionPath { get; }

        public string NearPath { get; }

        public string NearGuid { get; }

        /// <summary>Same prefab as Near: the pool builds the stripped variant from it.</summary>
        public string MidPath { get; }

        /// <summary>Far is always the in-house provider key; empty means no Far form.</summary>
        public string InHouseFallbackKey { get; }

        public VfxCategory Category { get; }

        public OverdrawClass Overdraw { get; }

        public int Prewarm { get; }

        public int Max { get; }

        public bool MidStripped { get; }

        public bool LargeNearCap { get; }

        public float LightSeconds { get; }

        public bool LongLived { get; }
    }

    /// <summary>
    ///     Pure builder plan. The editor builder and the offline tests both consume this, so determinism and the
    ///     owned-path rule are provable without Unity.
    /// </summary>
    public static class VefectsExplosionPlan
    {
        public static VefectsExplosionPlanRow[] Build()
        {
            var rows = new VefectsExplosionPlanRow[VefectsExplosionTable.All.Length];
            for (var i = 0; i < rows.Length; i++)
            {
                var entry = VefectsExplosionTable.All[i];
                rows[i] = new VefectsExplosionPlanRow(
                    entry.KeyId,
                    entry.Name,
                    entry.DefinitionPath,
                    entry.NearPath,
                    entry.NearGuid,
                    entry.NearPath,
                    entry.InHouseFallbackKey,
                    entry.Category,
                    entry.Overdraw,
                    entry.Prewarm,
                    entry.Max,
                    entry.MidStripped,
                    entry.LargeNearCap,
                    entry.LightSeconds,
                    entry.LongLived);
            }

            return rows;
        }

        /// <summary>Fresh array equal to <see cref="Build" />; returns false on the first differing field.</summary>
        public static bool IsDeterministic()
        {
            var first = Build();
            var second = Build();
            if (first.Length != second.Length) return false;
            return Fingerprint(first) == Fingerprint(second);
        }

        /// <summary>True when every generated asset path is under the VFX generated roots.</summary>
        public static bool OwnsOnlyGeneratedPaths()
        {
            var rows = Build();
            for (var i = 0; i < rows.Length; i++)
            {
                if (!rows[i].DefinitionPath.StartsWith(VefectsExplosionTable.DefinitionRoot + "/", StringComparison.Ordinal))
                    return false;
            }

            return VefectsExplosionTable.ProviderPath.StartsWith(
                VefectsExplosionTable.ProviderFolder + "/", StringComparison.Ordinal);
        }

        /// <summary>Stable FNV-1a fingerprint over every plan field, for the determinism test and diagnostics.</summary>
        public static string Fingerprint(VefectsExplosionPlanRow[] rows)
        {
            if (rows == null) return "0";
            uint hash = 2166136261;
            var builder = new StringBuilder(32);
            for (var i = 0; i < rows.Length; i++)
            {
                hash = Mix(hash, rows[i].KeyId);
                hash = Mix(hash, rows[i].Name);
                hash = Mix(hash, rows[i].DefinitionPath);
                hash = Mix(hash, rows[i].NearPath);
                hash = Mix(hash, rows[i].NearGuid);
                hash = Mix(hash, rows[i].MidPath);
                hash = Mix(hash, rows[i].InHouseFallbackKey);
                hash = Mix(hash, (int)rows[i].Category);
                hash = Mix(hash, (int)rows[i].Overdraw);
                hash = Mix(hash, rows[i].Prewarm);
                hash = Mix(hash, rows[i].Max);
                hash = Mix(hash, rows[i].MidStripped ? 1 : 0);
                hash = Mix(hash, rows[i].LargeNearCap ? 1 : 0);
                hash = Mix(hash, (int)(rows[i].LightSeconds * 1000f));
                hash = Mix(hash, rows[i].LongLived ? 1 : 0);
            }

            builder.Append(hash.ToString("x8"));
            return builder.ToString();
        }

        private static uint Mix(uint hash, string value)
        {
            if (string.IsNullOrEmpty(value)) return Mix(hash, 0);
            for (var i = 0; i < value.Length; i++) hash = Mix(hash, value[i]);
            return Mix(hash, -1);
        }

        private static uint Mix(uint hash, int value)
        {
            unchecked
            {
                hash ^= (uint)value;
                return hash * 16777619;
            }
        }
    }
}
