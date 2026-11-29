using UnityEngine;

namespace Zombera.Characters.Modular
{
    /// <summary>
    ///     Project-owned garment definition replacing UMA's Slot + Overlay + WardrobeRecipe + MeshHide quartet.
    /// </summary>
    [CreateAssetMenu(menuName = "Zombera/Modular Rig/Garment Definition", fileName = "Garment_New")]
    public sealed class ModularGarmentDefinition : ScriptableObject
    {
        [Header("Identity")]
        [Tooltip("Race-neutral canonical ID, e.g. White_Shirt, Camo_Pants, Camo_Boots.")]
        [SerializeField] private string _garmentId = string.Empty;
        [SerializeField] private ModularWardrobeSlot _slot = ModularWardrobeSlot.Chest;

        [Header("Skinned FBX Prefabs (Shared Bone Names)")]
        [SerializeField] private GameObject _malePrefab;
        [SerializeField] private GameObject _femalePrefab;

        [Header("Body Hiding & Dismemberment")]
        [Tooltip("Body zones clipped by Zombera/ModularCharacter shader while this garment is worn.")]
        [SerializeField] private BodyHideZone _hideBodyZones = BodyHideZone.None;

        [Tooltip("Dismemberment zones that hide this whole garment (e.g. Head for hats/hair/beards).")]
        [SerializeField] private DismemberZone _hideWhenSevered = DismemberZone.None;

        [Tooltip("If true and Head is severed, clones this accessory onto the flying severed head.")]
        [SerializeField] private bool _attachToSeveredHead;

        [Header("Appearance")]
        [SerializeField] private Material _materialOverride;
        [SerializeField] private Color _defaultTint = Color.white;

        public string GarmentId => string.IsNullOrWhiteSpace(_garmentId) ? name : _garmentId;
        public ModularWardrobeSlot Slot => _slot;
        public GameObject MalePrefab => _malePrefab;
        public GameObject FemalePrefab => _femalePrefab;
        public BodyHideZone HideBodyZones => _hideBodyZones;
        public DismemberZone HideWhenSevered => _hideWhenSevered;
        public bool AttachToSeveredHead => _attachToSeveredHead;
        public Material MaterialOverride => _materialOverride;
        public Color DefaultTint => _defaultTint;

        public GameObject GetPrefab(ModularGender gender)
        {
            if (gender == ModularGender.Female && _femalePrefab != null) return _femalePrefab;
            if (gender == ModularGender.Male && _malePrefab != null) return _malePrefab;
            return _malePrefab != null ? _malePrefab : _femalePrefab;
        }

        public void Configure(
            string garmentId,
            ModularWardrobeSlot slot,
            GameObject malePrefab,
            GameObject femalePrefab,
            BodyHideZone hideBodyZones,
            DismemberZone hideWhenSevered,
            bool attachToSeveredHead,
            Material materialOverride,
            Color defaultTint)
        {
            _garmentId = garmentId;
            _slot = slot;
            _malePrefab = malePrefab;
            _femalePrefab = femalePrefab;
            _hideBodyZones = hideBodyZones;
            _hideWhenSevered = hideWhenSevered;
            _attachToSeveredHead = attachToSeveredHead;
            _materialOverride = materialOverride;
            _defaultTint = defaultTint;
        }
    }
}

