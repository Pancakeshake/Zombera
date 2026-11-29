using System;
using System.Collections.Generic;
using UnityEngine;

namespace Zombera.Characters.Modular
{
    /// <summary>
    ///     Randomizes modular outfits, hair, beards, subtle body morphs, and undead blood/infection
    ///     shader state on pooled or freshly spawned modular zombies. Resets dismembered limbs on every
    ///     spawn/pool reuse so decapitated zombies never recycle broken.
    /// </summary>
    [DisallowMultipleComponent]
    [RequireComponent(typeof(ModularCharacterRig))]
    public sealed class ModularZombieAppearance : MonoBehaviour
    {
        private static int _spawnSequence;

        private static readonly Color[] ZombieSkinPalettes =
        {
            new Color(0.66f, 0.72f, 0.62f, 1f),
            new Color(0.62f, 0.66f, 0.58f, 1f),
            new Color(0.72f, 0.69f, 0.61f, 1f),
            new Color(0.56f, 0.61f, 0.55f, 1f),
            new Color(0.68f, 0.63f, 0.56f, 1f),
            new Color(0.50f, 0.55f, 0.52f, 1f)
        };

        private static readonly Color[] HairPalettes =
        {
            new Color(0.14f, 0.11f, 0.09f, 1f),
            new Color(0.26f, 0.18f, 0.12f, 1f),
            new Color(0.38f, 0.34f, 0.28f, 1f),
            new Color(0.46f, 0.44f, 0.42f, 1f),
            new Color(0.35f, 0.20f, 0.12f, 1f)
        };

        private static readonly Color[] UndeadEyePalettes =
        {
            new Color(0.74f, 0.78f, 0.66f, 1f),
            new Color(0.68f, 0.72f, 0.74f, 1f),
            new Color(0.76f, 0.62f, 0.56f, 1f),
            new Color(0.62f, 0.68f, 0.54f, 1f)
        };

        [SerializeField] private ModularCharacterRig _rig;
        [SerializeField] private bool _randomizeOnEnable = true;
        [SerializeField] [Range(0f, 1f)] private float _minInfection = 0.72f;
        [SerializeField] [Range(0f, 1f)] private float _maxInfection = 0.96f;
        [SerializeField] [Range(0f, 1f)] private float _minBlood = 0.22f;
        [SerializeField] [Range(0f, 1f)] private float _maxBlood = 0.68f;

        private readonly List<ModularGarmentDefinition> _slotScratch = new(16);

        private void Reset()
        {
            _rig = GetComponent<ModularCharacterRig>();
        }

        private void Awake()
        {
            if (_rig == null) _rig = GetComponent<ModularCharacterRig>();
        }

        private void OnEnable()
        {
            if (!_randomizeOnEnable || !Application.isPlaying) return;
            ApplyRandomZombieLook(0);
        }

        /// <summary>
        ///     Resets gore/limbs, equips a random weathered survivor outfit from
        ///     <see cref="ModularCharacterCatalog"/>, and applies undead skin/eye/blood/infection styling.
        ///     Pass a non-zero <paramref name="seed"/> for deterministic testing or visual previews.
        /// </summary>
        public void ApplyRandomZombieLook(int seed = 0)
        {
            if (_rig == null) _rig = GetComponent<ModularCharacterRig>();
            if (_rig == null) return;

            _rig.EnsureInitialized();
            _rig.ResetGore();
            _rig.ClearAllGarments();

            var resolvedSeed = seed != 0
                ? seed
                : unchecked(System.Environment.TickCount ^ (++_spawnSequence * 7919) ^ transform.position.GetHashCode());
            var rng = new System.Random(resolvedSeed);

            ApplyUndeadColorsAndMorphs(rng);

            var catalog = ModularCharacterCatalog.LoadDefault();
            if (catalog == null) return;

            EquipRandomFromSlot(catalog, ModularWardrobeSlot.Chest, 0.92, true, rng);
            EquipRandomFromSlot(catalog, ModularWardrobeSlot.Legs, 0.96, true, rng);
            EquipRandomFromSlot(catalog, ModularWardrobeSlot.Feet, 0.85, true, rng);
            EquipRandomFromSlot(catalog, ModularWardrobeSlot.Hands, 0.22, true, rng);
            EquipRandomFromSlot(catalog, ModularWardrobeSlot.Back, 0.14, true, rng);
            var wearingHelmet = EquipRandomFromSlot(catalog, ModularWardrobeSlot.Helmet, 0.18, true, rng);
            if (!wearingHelmet)
                EquipRandomFromSlot(catalog, ModularWardrobeSlot.Hair, 0.82, false, rng);

            if (_rig.Gender == ModularGender.Male)
                EquipRandomFromSlot(catalog, ModularWardrobeSlot.Beard, 0.45, false, rng);
        }

        private void ApplyUndeadColorsAndMorphs(System.Random rng)
        {
            var skin = ZombieSkinPalettes[rng.Next(ZombieSkinPalettes.Length)];
            var hair = HairPalettes[rng.Next(HairPalettes.Length)];
            var eye = UndeadEyePalettes[rng.Next(UndeadEyePalettes.Length)];

            _rig.SetSkinColor(skin);
            _rig.SetHairColor(hair);
            _rig.SetEyeColor(eye);
            _rig.SetHeightScale(LerpRange(rng, 0.94f, 1.05f));

            _rig.ResetAllMorphs();
            _rig.SetMorphWeight("upperWeight", LerpRange(rng, 0f, 38f));
            _rig.SetMorphWeight("muscle", LerpRange(rng, 0f, 35f));
            _rig.SetMorphWeight("belly", LerpRange(rng, 0f, 40f));
            _rig.SetMorphWeight("headSize", LerpRange(rng, 0f, 22f));

            _rig.SetInfectedProgress(LerpRange(rng, _minInfection, _maxInfection));
            _rig.SetBloodAmount(LerpRange(rng, _minBlood, _maxBlood));
            _rig.SetWetness(LerpRange(rng, 0.12f, 0.38f));
        }

        private bool EquipRandomFromSlot(
            ModularCharacterCatalog catalog,
            ModularWardrobeSlot slot,
            double equipChance,
            bool grimyClothTint,
            System.Random rng)
        {
            if (rng.NextDouble() > equipChance) return false;

            catalog.GetGarmentsForSlot(slot, _slotScratch);
            FilterForGender(_slotScratch, _rig.Gender);
            if (_slotScratch.Count == 0) return false;

            var pick = _slotScratch[rng.Next(_slotScratch.Count)];
            Color? tint = null;
            if (!grimyClothTint)
            {
                tint = _rig.HairColor;
            }
            else
            {
                var grime = LerpRange(rng, 0.62f, 0.88f);
                tint = new Color(grime, grime * 0.98f, grime * 0.94f, 1f);
            }

            return _rig.EquipGarment(pick, tint);
        }

        private static void FilterForGender(List<ModularGarmentDefinition> list, ModularGender gender)
        {
            for (var i = list.Count - 1; i >= 0; i--)
            {
                var def = list[i];
                var prefab = def != null
                    ? (gender == ModularGender.Female ? def.FemalePrefab : def.MalePrefab)
                    : null;
                if (prefab == null) list.RemoveAt(i);
            }
        }

        private static float LerpRange(System.Random rng, float min, float max)
        {
            return min + (float)rng.NextDouble() * (max - min);
        }
    }
}
