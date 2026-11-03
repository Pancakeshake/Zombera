using UnityEngine;

namespace Zombera.Vfx.Runtime
{
    /// <summary>One keyed effect and its three LOD prefabs. Packs and the in-house provider both supply these.</summary>
    [CreateAssetMenu(fileName = "VfxEffectDefinition", menuName = "Zombera/VFX/Effect Definition")]
    public class VfxEffectDefinition : ScriptableObject
    {
        [SerializeField] private string keyId = "impact.bullet.concrete";
        [SerializeField] private GameObject nearPrefab;
        [SerializeField] private GameObject midPrefab;
        [SerializeField] private GameObject farPrefab;
        [SerializeField] private VfxCategory category = VfxCategory.Impact;
        [SerializeField] private OverdrawClass overdraw = OverdrawClass.Small;
        [SerializeField] private int prewarm = 4;
        [SerializeField] private int max = 32;
        [SerializeField] private bool longLived;
        [SerializeField] private float nearDistance = VfxLodPolicy.DefaultNearDistance;
        [SerializeField] private float midDistance = VfxLodPolicy.DefaultMidDistance;
        [SerializeField] private float farDistance = VfxLodPolicy.DefaultFarDistance;

        private VfxLodPolicy _lod;

        public string KeyId => keyId;

        public GameObject NearPrefab => nearPrefab;

        public GameObject MidPrefab => midPrefab;

        public GameObject FarPrefab => farPrefab;

        public VfxCategory Category => category;

        public OverdrawClass Overdraw => overdraw;

        public int Prewarm => prewarm;

        public int Max => max;

        /// <summary>True for looping, rate-driven emitters. One-shot definitions keep this false.</summary>
        public bool LongLived => longLived;

        public float NearDistance => nearDistance;

        public float MidDistance => midDistance;

        public float FarDistance => farDistance;

        public VfxLodPolicy Lod
        {
            get
            {
                if (_lod == null)
                {
                    _lod = new VfxLodPolicy(nearDistance, midDistance, farDistance, VfxQualityState.QualityTier);
                }

                _lod.NearDistance = nearDistance;
                _lod.MidDistance = midDistance;
                _lod.FarDistance = farDistance;
                _lod.QualityTier = VfxQualityState.QualityTier;
                return _lod;
            }
        }

        public GameObject PrefabFor(VfxLodBand band)
        {
            switch (band)
            {
                case VfxLodBand.Near: return nearPrefab;
                case VfxLodBand.Mid: return midPrefab;
                case VfxLodBand.Far: return farPrefab;
                default: return null;
            }
        }

        public virtual bool HasPrefab(VfxLodBand band) => PrefabFor(band) != null;

        public bool HasAnyPrefab => nearPrefab != null || midPrefab != null || farPrefab != null;

        public VfxLodBand BandFor(float distance, int qualityTier)
        {
            Lod.QualityTier = qualityTier;
            return Lod.RawBand(distance);
        }

        public VfxLodBand BandFor(float distance, VfxLodBand current, int qualityTier)
        {
            Lod.QualityTier = qualityTier;
            return Lod.Band(distance, current);
        }

        public float ScreenFill(float distance) => OverdrawScreenFill.EstimateScreenFill(overdraw, distance);

        public VfxKey ResolveKey(VfxKeyRegistry registry)
        {
            return registry.GetOrRegister(keyId);
        }

        private void OnValidate()
        {
            if (prewarm < 0) prewarm = 0;
            if (max < prewarm) max = prewarm;
            if (nearDistance < 1f) nearDistance = 1f;
            if (midDistance < nearDistance) midDistance = nearDistance;
            if (farDistance < midDistance) farDistance = midDistance;
        }
    }
}
