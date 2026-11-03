using System;
using Zombera.Vfx;
using Zombera.Vfx.Runtime;

namespace Zombera.Vfx.Editor
{
    /// <summary>Texture ids shared by the procedural in-house recipes. One material is generated per id.</summary>
    public enum InHouseTexture
    {
        Puff = 0,
        Spark = 1,
        Chunk = 2,
        Droplet = 3,
        Ring = 4,
        Flash = 5,
        Wisp = 6
    }

    /// <summary>Emitter shape ids kept independent of Unity so the catalog stays pure data.</summary>
    public enum InHouseShape
    {
        Hemisphere = 0,
        Cone = 1,
        Sphere = 2,
        Ring = 3
    }

    /// <summary>Plain RGBA colour; the editor recipe converts it to UnityEngine.Color.</summary>
    public readonly struct InHouseColor
    {
        public readonly float R;
        public readonly float G;
        public readonly float B;
        public readonly float A;

        public InHouseColor(float r, float g, float b, float a)
        {
            R = r;
            G = g;
            B = b;
            A = a;
        }
    }

    /// <summary>One in-house effect as authored data. No Unity objects are referenced here.</summary>
    public sealed class InHouseEffect
    {
        public InHouseEffect(
            string keyId,
            string name,
            VfxCategory category,
            OverdrawClass overdraw,
            int prewarm,
            int max,
            InHouseTexture texture,
            InHouseColor color,
            float lifetime,
            float startSpeed,
            float startSize,
            int burstCount,
            float gravity,
            InHouseShape shape,
            bool hasMid,
            bool hasFar,
            bool longLived = false,
            bool farOnly = false,
            bool noise = false)
        {
            KeyId = keyId;
            Name = name;
            Category = category;
            Overdraw = overdraw;
            Prewarm = prewarm;
            Max = max;
            Texture = texture;
            Color = color;
            Lifetime = lifetime;
            StartSpeed = startSpeed;
            StartSize = startSize;
            BurstCount = burstCount;
            Gravity = gravity;
            Shape = shape;
            HasMid = hasMid;
            HasFar = hasFar;
            LongLived = longLived;
            FarOnly = farOnly;
            Noise = noise;
        }

        public string KeyId { get; }

        public string Name { get; }

        public VfxCategory Category { get; }

        public OverdrawClass Overdraw { get; }

        public int Prewarm { get; }

        public int Max { get; }

        public InHouseTexture Texture { get; }

        public InHouseColor Color { get; }

        public float Lifetime { get; }

        public float StartSpeed { get; }

        public float StartSize { get; }

        public int BurstCount { get; }

        public float Gravity { get; }

        public InHouseShape Shape { get; }

        public bool HasMid { get; }

        public bool HasFar { get; }

        /// <summary>Looping, rate-driven emitter. The prefab's authored rate is the 1.0 reference for SetRate.</summary>
        public bool LongLived { get; }

        /// <summary>Only the Far prefab is generated; the effect cannot resolve in Near/Mid.</summary>
        public bool FarOnly { get; }

        /// <summary>Adds a noise module for drifting ambient particles.</summary>
        public bool Noise { get; }

        public int MidCount => BurstCount / 2 < 1 ? 1 : BurstCount / 2;
    }

    /// <summary>Complete v1 catalog. Partials group the sections so each file stays small.</summary>
    public static partial class InHouseCatalog
    {
        public static readonly InHouseEffect[] All;

        static InHouseCatalog()
        {
            All = BuildAll();
        }

        public static InHouseEffect Find(string keyId)
        {
            for (var i = 0; i < All.Length; i++)
            {
                if (string.Equals(All[i].KeyId, keyId, StringComparison.Ordinal)) return All[i];
            }

            return null;
        }

        public static string[] KeyIds()
        {
            var keys = new string[All.Length];
            for (var i = 0; i < All.Length; i++) keys[i] = All[i].KeyId;
            Array.Sort(keys, StringComparer.Ordinal);
            return keys;
        }

        private static InHouseEffect[] BuildAll()
        {
            var groups = new[]
            {
                Impacts, Blood, Movement, Weapon, Explosions, Building, Crafting,
                LongLivedEffects, Rts
            };
            var count = 0;
            for (var i = 0; i < groups.Length; i++) count += groups[i].Length;

            var all = new InHouseEffect[count];
            var index = 0;
            for (var i = 0; i < groups.Length; i++)
            {
                Array.Copy(groups[i], 0, all, index, groups[i].Length);
                index += groups[i].Length;
            }

            return all;
        }
    }
}
