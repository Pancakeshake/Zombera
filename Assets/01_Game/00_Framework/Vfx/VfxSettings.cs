using System;
using UnityEngine;

namespace Zombera.Vfx.Runtime
{
    [Serializable]
    public struct VfxCategoryCapSetting
    {
        public VfxCategory Category;
        public int MaxActive;
        public int MaxNewPerFrame;
        public float OverdrawCap;
    }

    [Serializable]
    public struct VfxImpactRowSetting
    {
        public SurfaceKind Surface;
        public ImpactClass Class;
        public string EffectKey;
        public string DecalKey;
        public string SfxCue;
        public float Scale;
    }

    /// <summary>Authored VFX configuration under Resources/VfxSettings.asset.</summary>
    [CreateAssetMenu(fileName = "VfxSettings", menuName = "Zombera/VFX/Settings")]
    public sealed class VfxSettings : ScriptableObject
    {
        [SerializeField] private VfxCategoryCapSetting[] categoryCaps;
        [SerializeField] private ScriptableObject[] providers;
        [SerializeField] private VfxImpactRowSetting[] impactRows;
        [SerializeField] private SurfaceKind[] layerDefaults;
        [SerializeField] private SurfaceKind fallbackSurface = SurfaceKind.Concrete;
        [SerializeField] private int maxLights = 6;
        [SerializeField] private float globalOverdrawCap = 1.5f;
        [SerializeField] private int globalActiveCap = 64;
        [SerializeField] private int handleCapacity = 128;
        [SerializeField] private bool heatHazeEnabled;
        [SerializeField] private float dustMotesHeightThreshold = 12f;
        [SerializeField] private Material decalMaterial;
        [SerializeField] private float scorchSizePerBlastMetre = 0.5f;
        // Half the 6 m rocket blast radius, the largest blastRadius any WeaponData uses.
        [SerializeField] private float scorchMaxSize = 3f;

        // The old bullet-decal cap, so an unknown blast still reads larger than a hole.
        private const float ScorchMinSize = 0.6f;

        public ScriptableObject[] ProviderAssets => providers;

        public VfxImpactRowSetting[] ImpactRows => impactRows;

        public VfxCategoryCapSetting[] CategoryCaps => categoryCaps;

        public int MaxLights => maxLights < 0 ? 0 : maxLights;

        public float GlobalOverdrawCap => globalOverdrawCap <= 0f ? 1.5f : globalOverdrawCap;

        public int GlobalActiveCap => globalActiveCap < 1 ? 1 : globalActiveCap;

        public int HandleCapacity => handleCapacity < 8 ? 8 : handleCapacity;

        public bool HeatHazeEnabled => heatHazeEnabled;

        /// <summary>Camera height above ground at which director-owned dust motes start showing.</summary>
        public float DustMotesHeightThreshold => dustMotesHeightThreshold <= 0f ? 12f : dustMotesHeightThreshold;

        public Material DecalMaterial => decalMaterial;

        /// <summary>Scorch decal width in metres for a blast of this radius.</summary>
        public float ScorchSize(float blastRadius) =>
            Mathf.Clamp(blastRadius * scorchSizePerBlastMetre, ScorchMinSize, Mathf.Max(ScorchMinSize, scorchMaxSize));

        public SurfaceKind FallbackSurface => fallbackSurface == SurfaceKind.Unknown
            ? SurfaceKind.Concrete
            : fallbackSurface;

        public static VfxSettings Load()
        {
            var loaded = Resources.Load<VfxSettings>("VfxSettings");
            if (loaded != null) return loaded;

            var fallback = CreateInstance<VfxSettings>();
            fallback.hideFlags = HideFlags.DontSave;
            return fallback;
        }

        public void ApplyRuntimeQuality()
        {
            VfxQualityState.HeatHazeEnabled = heatHazeEnabled;
        }

        public VfxCategoryCaps BuildCaps()
        {
            var maxActive = new int[VfxCategoryCaps.CategoryCount];
            var maxNew = new int[VfxCategoryCaps.CategoryCount];
            var overdraw = new float[VfxCategoryCaps.CategoryCount];

            for (var i = 0; i < VfxCategoryCaps.CategoryCount; i++)
            {
                var defaults = VfxCategoryCaps.Default((VfxCategory)i);
                maxActive[i] = defaults.MaxActive;
                maxNew[i] = defaults.MaxNewPerFrame;
                overdraw[i] = defaults.OverdrawCap;
            }

            if (categoryCaps != null)
            {
                for (var i = 0; i < categoryCaps.Length; i++)
                {
                    var index = (int)categoryCaps[i].Category;
                    if (index < 0 || index >= VfxCategoryCaps.CategoryCount) continue;
                    maxActive[index] = categoryCaps[i].MaxActive;
                    maxNew[index] = categoryCaps[i].MaxNewPerFrame;
                    overdraw[index] = categoryCaps[i].OverdrawCap;
                }
            }

            return new VfxCategoryCaps(maxActive, maxNew, overdraw);
        }

        public IVfxProvider[] BuildProviders(VfxKeyRegistry keys)
        {
            if (providers == null) return new IVfxProvider[0];

            var built = new IVfxProvider[providers.Length];
            for (var i = 0; i < providers.Length; i++)
            {
                var provider = providers[i] as IVfxProvider;
                built[i] = provider;
                if (provider is VfxPackProvider pack) pack.Initialize(keys);
                else if (provider is InHouseProvider house) house.Initialize(keys);
            }

            return built;
        }

        public SurfaceImpactMatrix BuildImpactMatrix(VfxKeyRegistry keys)
        {
            var matrix = new SurfaceImpactMatrix();
            if (impactRows == null) return matrix;

            for (var i = 0; i < impactRows.Length; i++)
            {
                var source = impactRows[i];
                var row = new SurfaceImpactRow(
                    Resolve(keys, source.EffectKey),
                    Resolve(keys, source.DecalKey),
                    source.SfxCue,
                    source.Scale <= 0f ? 1f : source.Scale);

                if (source.Surface == SurfaceKind.Unknown) matrix.SetFallback(row);
                else matrix.Set(source.Surface, source.Class, row);
            }

            return matrix;
        }

        public SurfaceKind LayerKind(int layer)
        {
            if (layerDefaults != null && layer >= 0 && layer < layerDefaults.Length) return layerDefaults[layer];
            return VfxSurfaceRules.LayerDefault(layer);
        }

        private static VfxKey Resolve(VfxKeyRegistry keys, string id)
        {
            return string.IsNullOrEmpty(id) ? new VfxKey(-1) : keys.GetOrRegister(id);
        }
    }
}
