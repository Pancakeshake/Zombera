#region

using System;
using UnityEngine;
using UMA.CharacterSystem;
using Zombera.UI.Menus.CharacterCreation;
using Random = UnityEngine.Random;

#endregion

namespace Zombera.Characters
{
    /// <summary>
    ///     Visual randomizer for humanoid rig prefabs.
    /// </summary>
    /// <remarks>
    ///     TWO VARIATION PATHS, because the targets are not the same kind of thing.
    ///     <para>
    ///     A live <see cref="DynamicCharacterAvatar" /> gets a full randomised profile - DNA, wardrobe and
    ///     colours - through <see cref="AppearanceProfileService" />.
    ///     </para>
    ///     <para>
    ///     A BAKED civilian (see <c>UmaCivilianBaker</c>) has no <see cref="DynamicCharacterAvatar" /> by
    ///     design: baking deletes it, which is the whole point, because it removes the per-spawn
    ///     generation cost. Calling <c>TryApplyProfile</c> on one cannot resolve an avatar, so it logs
    ///     <c>"No DynamicCharacterAvatar found ... Cannot apply UMA profile"</c> and changes nothing -
    ///     once per spawn. That is a silent failure with a console line attached, not variety. This
    ///     method therefore branches rather than calling into a path that cannot complete.
    ///     </para>
    ///     <para>
    ///     The non-UMA branch uses <see cref="uniformScaleRange" /> and the renderer tint fields. Those
    ///     were previously declared but never read - the scale was computed only to derive a DNA height
    ///     and then discarded - so this also puts them to use rather than leaving dead inspector fields.
    ///     </para>
    /// </remarks>
    [DisallowMultipleComponent]
    public sealed class NpcAppearanceVariantSpawner : MonoBehaviour
    {
        [SerializeField] private bool applyOnEnable;
        [SerializeField] private bool applyOnlyOnce = true;
        [SerializeField] private Vector2 uniformScaleRange = new(0.98f, 1.04f);
        [SerializeField] private bool applyRendererTint;
        [SerializeField] private Color[] rendererTintPalette =
        {
            new(0.95f, 0.92f, 0.86f, 1f),
            new(0.84f, 0.82f, 0.78f, 1f),
            new(0.76f, 0.74f, 0.70f, 1f)
        };
        [SerializeField] [Range(0f, 1f)] private float tintStrength = 0.12f;
        [SerializeField] private bool logRandomization;

        private bool _hasApplied;

        private void OnEnable()
        {
            if (applyOnEnable) ApplyRandomAppearanceNow();
        }

        public void ApplyRandomAppearanceNow(bool force = false)
        {
            if (!force && applyOnlyOnce && _hasApplied) return;

            var scale = Random.Range(uniformScaleRange.x, uniformScaleRange.y);

            var avatar = GetComponentInChildren<DynamicCharacterAvatar>();
            if (avatar != null)
                ApplyUmaProfile(scale, avatar);
            else
                ApplyRigVariation(scale);

            _hasApplied = true;

            if (logRandomization)
            {
                Debug.Log($"[NpcAppearanceVariantSpawner] Applied randomized humanoid visual to '{name}' " +
                          $"(path={(avatar != null ? "uma" : "rig")}, scale={scale:F3}).", this);
            }
        }

        /// <summary>Full UMA randomisation: DNA, wardrobe and colours, applied through the profile service.</summary>
        private void ApplyUmaProfile(float scale, DynamicCharacterAvatar avatar)
        {
            var profile = AppearanceProfileService.GenerateRandomProfile(ResolveRaceName(avatar));

            // Map legacy inspector range to profile DNA. 0.9-1.1 is the range the inspector exposed
            // before this component talked to the profile system at all.
            var heightDna = Mathf.InverseLerp(0.9f, 1.1f, scale);
            var heightEntry = profile.bodyValues.Find(e => e.dnaName == "height");
            if (heightEntry != null) heightEntry.dnaValue = heightDna;

            AppearanceProfileService.TryApplyProfile(gameObject, profile);
        }

        /// <summary>
        ///     Variation that works on any rig. Deliberately limited: without a UMA avatar there is no DNA
        ///     to write and no wardrobe to swap, so proportion and tint are what remain.
        /// </summary>
        private void ApplyRigVariation(float scale)
        {
            // Uniform only. A non-uniform scale on a skinned rig distorts the bind and is not recoverable
            // at runtime.
            transform.localScale = Vector3.one * scale;

            if (!applyRendererTint || rendererTintPalette == null || rendererTintPalette.Length == 0) return;

            var tint = rendererTintPalette[Random.Range(0, rendererTintPalette.Length)];
            var renderers = GetComponentsInChildren<SkinnedMeshRenderer>(true);
            for (var i = 0; i < renderers.Length; i++)
            {
                var material = renderers[i] != null ? renderers[i].material : null;
                if (material == null) continue;

                // Only touch materials that actually expose a colour, or this logs a shader-property
                // warning per renderer per spawn.
                if (material.HasProperty("_BaseColor"))
                    material.SetColor("_BaseColor", Color.Lerp(material.GetColor("_BaseColor"), tint, tintStrength));
                else if (material.HasProperty("_Color"))
                    material.SetColor("_Color", Color.Lerp(material.GetColor("_Color"), tint, tintStrength));
            }
        }

        /// <summary>
        ///     The race the avatar is actually on. Reading it rather than assuming "HumanMale" matters:
        ///     <c>GenerateRandomProfile</c> uses the name to choose hair and beard options, and a
        ///     hardcoded male name would offer a beard to a female avatar.
        /// </summary>
        private static string ResolveRaceName(DynamicCharacterAvatar avatar)
        {
            if (avatar == null || avatar.activeRace == null || string.IsNullOrEmpty(avatar.activeRace.name))
                return "HumanMale";

            return avatar.activeRace.name;
        }
    }
}
