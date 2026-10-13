using UnityEngine;
using UnityEngine.InputSystem;

namespace Zombera.BuildingSystem
{
    public sealed partial class BuildPlacementController
    {
        private void HandleSkinSelectionInput()
        {
            if (!enableSkinSelection || Keyboard.current == null) return;

            var requestedSkinIndex = -1;

            if (Keyboard.current[skinOneKey].wasPressedThisFrame)
                requestedSkinIndex = 0;
            else if (Keyboard.current[skinTwoKey].wasPressedThisFrame)
                requestedSkinIndex = 1;
            else if (Keyboard.current[skinThreeKey].wasPressedThisFrame)
                requestedSkinIndex = 2;
            else if (Keyboard.current[skinFourKey].wasPressedThisFrame)
                requestedSkinIndex = 3;
            else if (Keyboard.current[skinFiveKey].wasPressedThisFrame) requestedSkinIndex = 4;

            if (requestedSkinIndex < 0) return;

            _selectedSkinIndex = requestedSkinIndex;

            if (allowSkinSelectOutsideBuildMode && !IsBuildModeActive) EnterBuildMode();
        }

        private void ApplySelectedSkinMaterial(GameObject placedRoot)
        {
            if (placedRoot == null) return;

            var selectedMaterial = GetSelectedSkinMaterial();
            if (selectedMaterial == null) return;

            var renderers = placedRoot.GetComponentsInChildren<Renderer>(true);
            // ReSharper disable once ForeachCanBeConvertedToQueryUsingAnotherGetEnumerator
            foreach (var rend in renderers)
            {
                // Skip Window_Modular_* meshes — they keep their original glass/mesh materials.
                if (rend.name.IndexOf("Window_Modular", System.StringComparison.OrdinalIgnoreCase) >= 0
                    || rend.name.IndexOf("Window_Moulding", System.StringComparison.OrdinalIgnoreCase) >= 0)
                    continue;

                // SHARED access, never Renderer.material / Renderer.materials. The instance accessors
                // INSTANTIATE a private copy of every material on the renderer, so skinning one placed
                // piece allocated a duplicate material per slot and gave every placed piece a distinct
                // material — which defeats the SRP Batcher for the whole base and grows the material
                // count with the base rather than with the number of skins.
                //
                // Verified safe before changing it: nothing in the project mutates a placed structure's
                // material per instance. Selection highlighting goes through a MaterialPropertyBlock
                // (UnitSelectionVisual), which works with shared materials; the only two '.material.'
                // writes in the project are a bow projectile and an Enviro rain fix; and
                // RuntimePlacedStructureFixer - called immediately after this - touches no materials.
                // BuildingSkinReskinTool already assigns sharedMaterials for exactly the same reason.
                var current = rend.sharedMaterials;
                var slotCount = current?.Length ?? 0;

                if (slotCount == 0)
                {
                    rend.sharedMaterial = selectedMaterial;
                    continue;
                }

                // A fresh array rather than mutating 'current' in place: the shared array must never be
                // written through, or the change could reach the source prefab instead of this instance.
                var replacement = new Material[slotCount];
                for (var m = 0; m < slotCount; m++) replacement[m] = selectedMaterial;

                rend.sharedMaterials = replacement;
            }
        }

        private Material GetSelectedSkinMaterial()
        {
            if (wallSkinMaterials == null || wallSkinMaterials.Length == 0) return null;

            var clampedIndex = Mathf.Clamp(_selectedSkinIndex, 0, wallSkinMaterials.Length - 1);
            _selectedSkinIndex = clampedIndex;
            return wallSkinMaterials[clampedIndex];
        }
    }
}