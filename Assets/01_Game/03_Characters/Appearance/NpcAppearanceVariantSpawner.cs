#region

using System;
using System.Collections.Generic;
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
        private const string BaseColorProperty = "_BaseColor";
        private const string ColorProperty = "_Color";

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

        private readonly Dictionary<Material, MaterialBaseColor> _materialBaseColors = new();
        private bool _hasApplied;
        private bool _appliedUmaPath;
        private float _appliedScale;
        private int _appliedTintIndex = -1;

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
            {
                ApplyUmaProfile(scale, avatar);
                RecordUmaPath(scale);
            }
            else
            {
                ApplyRigVariation(scale);
            }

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

        private void RecordUmaPath(float scale)
        {
            _appliedUmaPath = true;
            _appliedScale = scale;
            _appliedTintIndex = -1;
        }

        /// <summary>
        ///     Variation that works on any rig. Deliberately limited: without a UMA avatar there is no DNA
        ///     to write and no wardrobe to swap, so proportion and tint are what remain.
        /// </summary>
        private void ApplyRigVariation(float scale)
        {
            var tintIndex = -1;
            if (applyRendererTint && rendererTintPalette != null && rendererTintPalette.Length > 0)
                tintIndex = Random.Range(0, rendererTintPalette.Length);

            ApplyRigLook(scale, tintIndex);
        }

        /// <summary>
        ///     The single rig write used by both the random roll and a restored saved look. It records what
        ///     was applied so the look can be captured again on the next save.
        /// </summary>
        private void ApplyRigLook(float scale, int tintIndex)
        {
            // Uniform only. A non-uniform scale on a skinned rig distorts the bind and is not recoverable
            // at runtime.
            transform.localScale = Vector3.one * scale;
            ApplyRigTint(tintIndex);

            _appliedUmaPath = false;
            _appliedScale = scale;
            _appliedTintIndex = tintIndex;
            _hasApplied = true;
        }

        /// <summary>
        ///     Lerps each renderer material from its cached base colour. Caching on the material instance
        ///     keeps a reused body from compounding tint through repeated loads.
        /// </summary>
        private void ApplyRigTint(int tintIndex)
        {
            if (tintIndex < 0 && _materialBaseColors.Count == 0) return;

            var renderers = GetComponentsInChildren<SkinnedMeshRenderer>(true);
            for (var i = 0; i < renderers.Length; i++)
            {
                var material = renderers[i] != null ? renderers[i].material : null;
                if (material == null) continue;
                if (!TryResolveBaseColor(material, out var baseColor)) continue;

                var hasTint = tintIndex >= 0
                              && rendererTintPalette != null
                              && tintIndex < rendererTintPalette.Length;
                var target = hasTint
                    ? Color.Lerp(baseColor.Color, rendererTintPalette[tintIndex], tintStrength)
                    : baseColor.Color;

                material.SetColor(baseColor.Property, target);
            }
        }

        private bool TryResolveBaseColor(Material material, out MaterialBaseColor baseColor)
        {
            if (_materialBaseColors.TryGetValue(material, out baseColor)) return true;

            if (material.HasProperty(BaseColorProperty))
                baseColor = new MaterialBaseColor(BaseColorProperty, material.GetColor(BaseColorProperty));
            else if (material.HasProperty(ColorProperty))
                baseColor = new MaterialBaseColor(ColorProperty, material.GetColor(ColorProperty));
            else
            {
                baseColor = default;
                return false;
            }

            _materialBaseColors[material] = baseColor;
            return true;
        }

        /// <summary>
        ///     Captures the rig look this component applied. False (and an empty json) before anything ran,
        ///     and on the UMA path, where there is no rig look to restore.
        /// </summary>
        public bool TryCaptureSurvivorLook(out string json)
        {
            json = string.Empty;
            if (!_hasApplied || _appliedUmaPath) return false;

            json = SurvivorLookCodec.Serialize(new SurvivorLook(_appliedScale, _appliedTintIndex));
            return true;
        }

        /// <summary>
        ///     Restores a saved rig look. False when the json is invalid or the body is UMA; an out-of-palette
        ///     tint is dropped to -1 rather than clamped onto the nearest colour.
        /// </summary>
        public bool TryApplySurvivorLook(string json)
        {
            if (GetComponentInChildren<DynamicCharacterAvatar>(true) != null) return false;
            if (!SurvivorLookCodec.TryParse(json, out var look)) return false;

            ApplyRigLook(look.Scale, ResolveTintIndex(look.TintIndex));
            return true;
        }

        private int ResolveTintIndex(int tintIndex)
        {
            if (tintIndex < 0) return -1;
            if (rendererTintPalette == null || rendererTintPalette.Length == 0) return -1;

            return tintIndex < rendererTintPalette.Length ? tintIndex : -1;
        }

        public static bool TryCaptureSurvivorLook(GameObject body, out string json)
        {
            json = string.Empty;

            var spawner = body != null
                ? body.GetComponentInChildren<NpcAppearanceVariantSpawner>(true)
                : null;

            return spawner != null && spawner.TryCaptureSurvivorLook(out json);
        }

        public static bool TryApplySurvivorLook(GameObject body, string json)
        {
            var spawner = body != null
                ? body.GetComponentInChildren<NpcAppearanceVariantSpawner>(true)
                : null;

            return spawner != null && spawner.TryApplySurvivorLook(json);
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

        private readonly struct MaterialBaseColor
        {
            public MaterialBaseColor(string property, Color color)
            {
                Property = property;
                Color = color;
            }

            public string Property { get; }
            public Color Color { get; }
        }
    }
}
