// Scope: one place that answers "how does this squad member look?" in the two forms the save system already
// stores (PlayerSaveProvider.Save): a UMA CharacterAppearanceProfile JSON, or a baked-survivor look JSON.
// Co-op uses it to replicate recruits so clients build the same body the Host sees.

using UnityEngine;
using Zombera.Characters.Modular;
using Zombera.Inventory;
using Zombera.Systems;
using Zombera.UI.Menus.CharacterCreation;

namespace Zombera.Characters
{
    public static class SquadAppearanceSnapshot
    {
        /// <summary>
        ///     Returns the <see cref="SquadBodyKind" /> of <paramref name="unit" /> and its appearance JSON:
        ///     a modular appearance profile for <see cref="SquadBodyKind.Uma" />, a survivor look for <see cref="SquadBodyKind.Survivor" />.
        /// </summary>
        public static int Capture(Unit unit, out string appearanceJson)
        {
            appearanceJson = string.Empty;
            if (unit == null) return SquadBodyKind.Uma;

            var hasSurvivor = unit.TryGetComponent(out SurvivorController _);
            var hasModularRig = unit.GetComponentInChildren<ModularCharacterRig>(true) != null;
            var bodyKind = SquadBodyKind.Resolve(hasSurvivor, hasModularRig);

            appearanceJson = bodyKind == SquadBodyKind.Survivor
                ? CaptureSurvivorLook(unit.gameObject)
                : CaptureModularProfile(unit);
            return bodyKind;
        }

        private static string CaptureSurvivorLook(GameObject body)
        {
            return NpcAppearanceVariantSpawner.TryCaptureSurvivorLook(body, out var lookJson) && lookJson != null
                ? lookJson
                : string.Empty;
        }

        private static string CaptureModularProfile(Unit unit)
        {
            if (unit.GetComponentInChildren<ModularCharacterRig>(true) == null) return string.Empty;

            AppearanceProfileService.TryCaptureProfile(unit.gameObject, out var profile);
            if (profile == null) return string.Empty;

            if (unit.TryGetComponent(out EquipmentSystem equipmentSystem))
                equipmentSystem.WriteUnderlyingWardrobe(profile.wardrobeSelection);

            return CharacterAppearanceProfile.Serialize(profile);
        }
    }
}

